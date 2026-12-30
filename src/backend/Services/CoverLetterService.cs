using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using CareerPilot.Api.Data;
using CareerPilot.Api.DTOs;
using CareerPilot.Api.Helpers;
using CareerPilot.Api.Telemetry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace CareerPilot.Api.Services;

/// <summary>
/// Carta de apresentação por vaga (spec 002, aprovada pelo Sergio em
/// 2026-12-30), no padrão da resposta ao recrutador
/// (JobFitAnalyzerService.GenerateRecruiterReplyAsync): perfil que
/// analisou a vaga, ProfileQA respondidas, mesmo cliente de IA padrão
/// (tarefa JobFitAndCascade — roteamento intocado), telemetria própria
/// (operação CoverLetter) e persistência por merge em
/// FitAnalysisJson.carta_apresentacao. Nada é enviado para fora; o texto
/// retornado é editável e quem decide o uso é o Sergio.
/// </summary>
public interface ICoverLetterService
{
    Task<CoverLetterResponse> GenerateAsync(
        int jobId,
        CancellationToken cancellationToken = default);
}

public class CoverLetterService(
    CareerPilotDbContext dbContext,
    IChatClient chatClient) : ICoverLetterService
{
    public async Task<CoverLetterResponse> GenerateAsync(
        int jobId,
        CancellationToken cancellationToken = default)
    {
        var job = await dbContext.JobOffers
            .FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken)
            ?? throw new KeyNotFoundException($"Vaga {jobId} não encontrada.");

        // Carta usa o perfil que analisou a vaga (como ATS e resposta
        // ao recrutador); sem perfil não há evidência para afirmar nada.
        var profile = await ActiveProfileResolver.ResolveAsync(
            dbContext, job.UserProfileId, cancellationToken)
            ?? throw new InvalidOperationException(
                "Nenhum perfil encontrado. Importe seu currículo antes de gerar a carta.");

        var qaList = await dbContext.ProfileQAs
            .AsNoTracking()
            .Where(q => q.UserProfileId == profile.Id && q.Answer != null)
            .OrderBy(q => q.Id)
            .Select(q => $"- [{q.Category ?? "geral"}] {q.Question} => {q.Answer}")
            .ToListAsync(cancellationToken);

        // Idioma determinístico, mesma regra do ATS (2026-12-29): vaga em
        // inglês ou exigindo inglês fluente/avançado gera carta em inglês.
        var language = AtsLanguageDetector.Detect(
            job.Title, job.Description, job.RequirementsJson);
        var requiresFluent = AtsLanguageDetector.RequiresFluentEnglish(
            job.Title, job.Description, job.RequirementsJson);
        var inventoryText = string.Join("\n",
            new[] { profile.RawText ?? string.Empty }.Concat(qaList));

        var systemPrompt = CoverLetterPrompt.BuildSystemPrompt(language, requiresFluent);
        var userPrompt = $"""
            ## Job Offer
            Title: {job.Title}
            Company: {job.Company}
            Job Description:
            {job.Description}

            ## Candidate (evidence inventory — the only source of truth)
            Name: {profile.FullName ?? "Candidate"}
            Resume: {profile.RawText ?? "(not provided)"}
            Additional Q&A: {(qaList.Count == 0 ? "(none)" : string.Join("\n", qaList))}
            """;

        var sw = Stopwatch.StartNew();
        ChatResponse response;
        try
        {
            response = await chatClient.GetResponseAsync(
                [
                    new ChatMessage(ChatRole.System, systemPrompt),
                    new ChatMessage(ChatRole.User, userPrompt)
                ],
                new ChatOptions { ResponseFormat = ChatResponseFormat.Json },
                cancellationToken);
        }
        catch (Exception ex)
        {
            await AiExecutionLogger.LogAsync(
                dbContext, "CoverLetter", job.Id, null,
                sw.ElapsedMilliseconds, false, ex.Message, cancellationToken);
            throw;
        }

        await AiExecutionLogger.LogAsync(
            dbContext, "CoverLetter", job.Id, response,
            sw.ElapsedMilliseconds, true, null, cancellationToken);

        var rawLetter = ExtractLetterText(response.Text ?? string.Empty);
        if (string.IsNullOrWhiteSpace(rawLetter))
        {
            throw new InvalidOperationException(
                "A IA não retornou texto de carta. Tente gerar novamente.");
        }

        var (letter, removedTerms) = CoverLetterGuard.Apply(
            rawLetter, job.RequirementsJson, inventoryText, requiresFluent);

        job.FitAnalysisJson = MergeCoverLetterIntoAnalysis(job.FitAnalysisJson, letter);
        job.UpdatedAt = DateTime.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        return new CoverLetterResponse(
            job.Id, language, letter, removedTerms, DateTime.UtcNow);
    }

    private static string ExtractLetterText(string raw)
    {
        var cleaned = JsonCleanupHelper.StripMarkdownCodeFence(raw);
        try
        {
            using var doc = JsonDocument.Parse(cleaned);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var key in new[] { "carta_apresentacao", "cover_letter", "letter" })
                {
                    if (doc.RootElement.TryGetProperty(key, out var value) &&
                        value.ValueKind == JsonValueKind.String &&
                        !string.IsNullOrWhiteSpace(value.GetString()))
                    {
                        return value.GetString()!.Trim();
                    }
                }
            }
            else if (doc.RootElement.ValueKind == JsonValueKind.String)
            {
                return doc.RootElement.GetString()?.Trim() ?? string.Empty;
            }
        }
        catch (JsonException)
        {
            // Modelo respondeu texto puro: usa como carta (guardas abaixo).
        }

        return cleaned.Trim();
    }

    private static string MergeCoverLetterIntoAnalysis(string? existingJson, string letter)
    {
        var dict = new Dictionary<string, object?>();
        if (!string.IsNullOrWhiteSpace(existingJson))
        {
            try
            {
                dict = JsonSerializer.Deserialize<Dictionary<string, object?>>(existingJson)
                       ?? new();
            }
            catch
            {
                dict = new();
            }
        }

        // Merge como resposta_recrutador: preserva análise e resposta,
        // sobrescreve só a carta.
        dict["carta_apresentacao"] = letter;
        return JsonSerializer.Serialize(dict);
    }
}

public static class CoverLetterPrompt
{
    public static string BuildSystemPrompt(string language, bool requiresFluentEnglish)
    {
        var languageName = language == AtsLanguageDetector.English
            ? "ENGLISH (en-US)"
            : "PORTUGUESE (pt-BR)";
        var englishLevelRule = requiresFluentEnglish
            ? "The role requires fluent English and the inventory evidences daily English communication in international teams; you may state fluent English."
            : "Never claim fluent English (\"Fluent English\"/\"Inglês fluente\"); the candidate's evidenced level is advanced English. If you mention English at all, say advanced.";

        return $$"""
            You are a career assistant that drafts a cover letter for one specific job application.
            MANDATORY LANGUAGE RULE: write 100% of the letter (greeting, body, closing) in {{languageName}}. Ignore the UI language.
            EVIDENCE RULE (strict factual accuracy): use ONLY facts evidenced in the candidate inventory below (resume + Q&A). Never invent or exaggerate experience, skills, certifications, employers, dates or results, and never copy a job requirement into the letter as if the candidate had it when the inventory does not evidence it. Study is presented as study, never as production experience. Do not understate evidenced achievements either.
            ENGLISH LEVEL RULE: {{englishLevelRule}}
            STRUCTURE: greeting; 2-4 short paragraphs connecting evidenced experience to this role/company; closing with availability to talk; sign with the candidate name. Professional, direct tone. No placeholders like [Company] or [Your Name] — use the real names given, or omit the detail.
            Respond EXCLUSIVELY with valid JSON:
            {
              "carta_apresentacao": "The full cover letter text, with \n between paragraphs"
            }
            """;
    }
}

/// <summary>
/// Guardas determinísticas sobre a carta do modelo (precisão factual):
/// frase com skill técnica da stack da vaga sem evidência no inventário
/// sai (mesmo conceito de AtsUnevidencedSkillStripper no ATS) ou é
/// corrigida para a variante evidenciada (SAP S/4HANA → SAP HANA);
/// fluência de inglês só permanece quando a vaga exige fluente — o nível
/// comprovado do usuário é avançado (2026-12-29).
/// </summary>
public static class CoverLetterGuard
{
    private static readonly (string From, string To)[] FluentToAdvanced =
    [
        ("Fluent English", "Advanced English"),
        ("fluent English", "advanced English"),
        ("English fluency", "Advanced English"),
        ("english fluency", "advanced English"),
        ("fluent in English", "advanced in English"),
        ("Inglês fluente", "Inglês avançado"),
        ("inglês fluente", "inglês avançado"),
        ("Fluência em inglês", "Inglês avançado"),
        ("fluência em inglês", "inglês avançado"),
        ("fluente em inglês", "avançado em inglês")
    ];

    public static (string Letter, IReadOnlyList<string> RemovedTerms) Apply(
        string letter,
        string? requirementsJson,
        string? inventoryText,
        bool requiresFluentEnglish)
    {
        var removed = new List<string>();
        var result = letter.Trim();

        if (!requiresFluentEnglish)
        {
            foreach (var (from, to) in FluentToAdvanced)
            {
                result = result.Replace(from, to, StringComparison.Ordinal);
            }
        }

        if (!string.IsNullOrWhiteSpace(requirementsJson) &&
            !string.IsNullOrWhiteSpace(inventoryText))
        {
            var inventory = ProfileQaSelector.Normalize(inventoryText);
            foreach (var keyword in AtsCoverageCalculator.ExtractStackKeywords(requirementsJson))
            {
                if (!LooksLikeTechTerm(keyword)) continue;
                if (AtsCoverageCalculator.HasInventoryEvidence(keyword, inventory)) continue;

                var normalizedKeyword = ProfileQaSelector.Normalize(keyword);
                if (!ProfileQaSelector.Normalize(result).Contains(normalizedKeyword)) continue;

                // Variante evidenciada corrige o termo; sem variante, a
                // frase inteira sai — remover só a palavra quebraria a
                // frase e manteria a afirmação inventada.
                var variant = InventoryVariant(keyword, inventoryText, inventory);
                if (variant is not null)
                {
                    result = ReplaceTerm(result, keyword, variant);
                }
                else
                {
                    result = RemoveSentencesContaining(result, normalizedKeyword);
                }
                removed.Add(keyword);
            }
        }

        result = Regex.Replace(result, @"\n{3,}", "\n\n").Trim();
        return (result, removed);
    }

    private static string RemoveSentencesContaining(string text, string normalizedTerm)
    {
        var paragraphs = text.Split("\n\n", StringSplitOptions.None)
            .Select(paragraph =>
            {
                var sentences = Regex.Split(paragraph, @"(?<=[.!?])\s+")
                    .Where(sentence =>
                        !ProfileQaSelector.Normalize(sentence).Contains(normalizedTerm))
                    .ToList();
                return string.Join(" ", sentences).Trim();
            })
            .Where(paragraph => paragraph.Length > 0);
        return string.Join("\n\n", paragraphs);
    }

    private static string ReplaceTerm(string text, string term, string replacement)
    {
        var index = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        while (index >= 0)
        {
            text = text[..index] + replacement + text[(index + term.Length)..];
            index = text.IndexOf(term, index + replacement.Length,
                StringComparison.OrdinalIgnoreCase);
        }
        return text;
    }

    private static string? InventoryVariant(
        string keyword, string inventoryText, string normalizedInventory)
    {
        // SAP S/4HANA -> SAP HANA quando o inventário afirma a variante
        // (mesma regra do AtsUnevidencedSkillStripper).
        var tokens = keyword.Split([' ', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length < 2) return null;
        var last = tokens[^1]
            .Split(['/', '-', '_'], StringSplitOptions.RemoveEmptyEntries)
            .Select(part => new string(part.SkipWhile(c => !char.IsLetter(c)).ToArray()))
            .OrderByDescending(part => part.Length)
            .FirstOrDefault() ?? string.Empty;
        if (last.Length < 3) return null;
        var variant = $"{tokens[0]} {last}";
        return normalizedInventory.Contains(ProfileQaSelector.Normalize(variant))
            ? variant
            : null;
    }

    private static bool LooksLikeTechTerm(string skill)
    {
        if (skill.Any(char.IsDigit)) return true;
        var words = skill.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => w.Length >= 2 &&
                           w.All(c => !char.IsLetter(c) || char.IsUpper(c)) &&
                           w.Any(char.IsLetter)))
        {
            return true; // sigla: AKS, RPA
        }
        return words.Length == 1 && char.IsUpper(skill[0]); // Datadog, Kafka
    }
}
