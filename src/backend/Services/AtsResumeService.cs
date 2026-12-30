using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using CareerPilot.Api.Data;
using CareerPilot.Api.Helpers;
using CareerPilot.Api.Telemetry;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Playwright;

namespace CareerPilot.Api.Services;

public interface IAtsResumeService
{
    Task<AtsResumeResult> GenerateAndSaveAsync(int jobId, CancellationToken cancellationToken = default);

    Task<AtsResumeOutput> GenerateCustomAsync(
        int jobId,
        IReadOnlyList<int>? milestoneIds,
        string format,
        bool forceRegenerate = false,
        CancellationToken cancellationToken = default);
}

public record AtsResumeResult(
    string FileName,
    string SavedPath,
    byte[] PdfBytes
);

public record AtsResumeOutput(
    string Format,
    string FileName,
    string Language,
    string Html,
    string? SavedPath,
    byte[]? FileBytes,
    bool FromCache = false,
    DateTime? GeneratedAt = null,
    AtsCoverageReport? Coverage = null
);

public class AtsResumeService : IAtsResumeService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly CareerPilotDbContext _dbContext;
    private readonly IChatClient _chatClient;
    private readonly Options.AtsBudgetOptions _budget;
    private readonly IHostEnvironment _environment;
    private readonly IEvidenceAdvisoryService? _evidenceAdvisory;
    private readonly ILogger<AtsResumeService>? _logger;

    public AtsResumeService(
        CareerPilotDbContext dbContext,
        IChatClient chatClient,
        IHostEnvironment environment,
        IAiProviderFactory? providerFactory = null,
        Microsoft.Extensions.Options.IOptions<Options.AtsBudgetOptions>? budgetOptions = null,
        IEvidenceAdvisoryService? evidenceAdvisory = null,
        ILogger<AtsResumeService>? logger = null)
    {
        _dbContext = dbContext;
        _budget = budgetOptions?.Value ?? new Options.AtsBudgetOptions();
        _chatClient = providerFactory?.GetClientForTask(Options.AiTaskType.AtsResumeGenerator) ?? chatClient;
        _environment = environment;
        _evidenceAdvisory = evidenceAdvisory;
        _logger = logger;
    }

    public async Task<AtsResumeResult> GenerateAndSaveAsync(
        int jobId,
        CancellationToken cancellationToken = default)
    {
        var output = await GenerateCustomAsync(jobId, null, "pdf", cancellationToken: cancellationToken);
        return new AtsResumeResult(output.FileName, output.SavedPath!, output.FileBytes!);
    }

    public async Task<AtsResumeOutput> GenerateCustomAsync(
        int jobId,
        IReadOnlyList<int>? milestoneIds,
        string format,
        bool forceRegenerate = false,
        CancellationToken cancellationToken = default)
    {
        var normalizedFormat = string.IsNullOrWhiteSpace(format)
            ? "pdf"
            : format.Trim().ToLowerInvariant();

        if (normalizedFormat is not ("preview" or "pdf" or "docx"))
        {
            throw new ArgumentException("Formato inválido. Use 'preview', 'pdf' ou 'docx'.");
        }

        var job = await _dbContext.JobOffers
            .AsNoTracking()
            .FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken)
            ?? throw new KeyNotFoundException($"Vaga {jobId} não encontrada.");

        // ATS usa o perfil que analisou a vaga (ou o ativo, em vagas legadas).
        var profile = await ActiveProfileResolver.ResolveAsync(_dbContext, job.UserProfileId, cancellationToken)
            ?? throw new InvalidOperationException("Nenhum perfil encontrado. Importe seu currículo primeiro.");

        var answeredQas = await _dbContext.ProfileQAs
            .AsNoTracking()
            .Where(q => q.UserProfileId == profile.Id && q.Answer != null)
            .OrderBy(q => q.Id)
            .ToListAsync(cancellationToken);
        // Fase 7.2: só as respostas relevantes para esta vaga entram no
        // prompt (promovidas da preparação sempre entram), com teto.
        var qaList = ProfileQaSelector
            .Select(answeredQas, $"{job.Title} {job.Description} {job.RequirementsJson}", _budget.MaxProfileQa)
            .Select(q => $"- [{q.Category ?? "geral"}] {q.Question} => {q.Answer}")
            .ToList();

        var selectedMilestones = milestoneIds is { Count: > 0 }
            ? await _dbContext.ProjectMilestones
                .AsNoTracking()
                .Where(m => milestoneIds.Contains(m.Id))
                .OrderBy(m => m.Id)
                .ToListAsync(cancellationToken)
            : [];

        // Cache persistido: preview, PDF e DOCX reaproveitam o payload já
        // gerado enquanto as entradas não mudarem (fingerprint). Só a
        // geração de verdade chama o LLM e grava telemetria.
        // Idioma do ATS decidido deterministicamente (regra 2026-12-29,
        // correção 15:08): vaga em inglês ou exigindo inglês fluente ou
        // avançado => currículo em inglês; senão português. O modelo
        // não decide mais o idioma.
        var atsLanguage = AtsLanguageDetector.Detect(job.Title, job.Description, job.RequirementsJson);
        var fingerprint = ComputeFingerprint(job, profile, qaList, selectedMilestones) + "|" + _budget.FingerprintMaterial() + "|ats-title-v2|ats-no-projects-v3|ats-rich-v4|ats-qwen4-nothink-v5|ats-lang-v7|" + atsLanguage;
        AtsResumePayload resumeData;
        var fromCache = false;
        DateTime? generatedAt;

        if (!forceRegenerate &&
            !string.IsNullOrWhiteSpace(job.AtsResumeJson) &&
            string.Equals(job.AtsResumeFingerprint, fingerprint, StringComparison.Ordinal))
        {
            resumeData = JsonSerializer.Deserialize<AtsResumePayload>(job.AtsResumeJson, JsonOptions)
                ?? throw new InvalidOperationException("Cache do currículo ATS inválido.");
            fromCache = true;
            generatedAt = job.AtsResumeGeneratedAt;
        }
        else
        {
            resumeData = await GenerateTailoredResumeDataAsync(
                job,
                profile,
                qaList,
                selectedMilestones,
                normalizedFormat,
                atsLanguage,
                cancellationToken);
            generatedAt = DateTime.UtcNow;

            var atsJson = JsonSerializer.Serialize(resumeData, JsonOptions);
            await _dbContext.JobOffers
                .Where(j => j.Id == job.Id)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(j => j.AtsResumeJson, atsJson)
                    .SetProperty(j => j.AtsResumeFingerprint, fingerprint)
                    .SetProperty(j => j.AtsResumeGeneratedAt, generatedAt), cancellationToken);
        }

        // O titulo sob o nome e o titulo profissional DO CANDIDATO, nunca o
        // cargo da vaga: se o LLM copiou o titulo da vaga, corrige a partir
        // da headline do curriculo base (vale tambem para payload em cache).
        resumeData.Language = atsLanguage;
        resumeData.TargetTitle = ResolveProfessionalTitle(resumeData.TargetTitle, job, profile, atsLanguage);
        resumeData.Projects = []; // sem seção de projetos relevantes (decisão do usuário, 28/12/2026)

        var html = BuildAtsHtml(resumeData);
        var isEnglish = string.Equals(resumeData.Language, "en", StringComparison.OrdinalIgnoreCase);
        var prefix = isEnglish ? "Resume" : "Curriculo";
        var candidateName = string.IsNullOrWhiteSpace(resumeData.FullName)
            ? (profile.FullName ?? "Candidate")
            : resumeData.FullName;

        var baseFileName = $"{prefix}_{SanitizeFileName(job.Company)}_{SanitizeFileName(candidateName)}";

        if (normalizedFormat == "preview")
        {
            var coverage = AtsCoverageCalculator.Calculate(
                job.RequirementsJson,
                JsonSerializer.Serialize(resumeData, JsonOptions),
                qaList.Count,
                answeredQas.Count,
                profile.RawText);
            coverage = await AttachEvidenceAdvisoryAsync(coverage, job.Id, profile.RawText, cancellationToken);
            return new AtsResumeOutput("preview", $"{baseFileName}.pdf", resumeData.Language, html, null, null, fromCache, generatedAt, coverage);
        }

        var outputDir = ResolveDocsCurriculoDirectory();
        Directory.CreateDirectory(outputDir);

        if (normalizedFormat == "docx")
        {
            var docxFileName = $"{baseFileName}.docx";
            var docxBytes = BuildAtsDocx(resumeData);
            var savedDocxPath = Path.Combine(outputDir, docxFileName);
            await File.WriteAllBytesAsync(savedDocxPath, docxBytes, cancellationToken);
            return new AtsResumeOutput("docx", docxFileName, resumeData.Language, html, savedDocxPath, docxBytes, fromCache, generatedAt);
        }

        var pdfFileName = $"{baseFileName}.pdf";
        var pdfBytes = await RenderHtmlToPdfAsync(html);
        var savedPdfPath = Path.Combine(outputDir, pdfFileName);
        await File.WriteAllBytesAsync(savedPdfPath, pdfBytes, cancellationToken);
        return new AtsResumeOutput("pdf", pdfFileName, resumeData.Language, html, savedPdfPath, pdfBytes, fromCache, generatedAt);
    }

    /// <summary>
    /// Pré-checagem consultiva de evidência (Kev) dos termos ausentes do
    /// recorte e sem evidência exata no inventário: pode revelar sinônimo
    /// evidenciado (ex.: "EF Core" x "Entity Framework Core"). Advisory
    /// apenas — qualquer falha mantém a cobertura determinística intacta.
    /// </summary>
    private async Task<AtsCoverageReport> AttachEvidenceAdvisoryAsync(
        AtsCoverageReport coverage,
        int jobId,
        string? inventoryText,
        CancellationToken cancellationToken)
    {
        if (_evidenceAdvisory is null || string.IsNullOrWhiteSpace(inventoryText))
        {
            return coverage;
        }

        var terms = coverage.MissingKeywords
            .Except(coverage.MissingButInInventory, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (terms.Count == 0)
        {
            return coverage;
        }

        try
        {
            var advisory = await _evidenceAdvisory.CheckAsync(inventoryText, terms, cancellationToken);
            _logger?.LogInformation(
                "Evidence advisory for job {JobId}: provider={Provider} available={Available} reason={Reason} terms={TermCount}.",
                jobId, advisory.Provider, advisory.Available, advisory.Reason ?? "-", terms.Count);
            return coverage with { EvidenceAdvisory = advisory };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Evidence advisory failed for job {JobId}; deterministic coverage kept.", jobId);
            return coverage;
        }
    }

    private string ResolveDocsCurriculoDirectory()
    {
        var dir = new DirectoryInfo(_environment.ContentRootPath);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "docs")))
        {
            dir = dir.Parent;
        }

        var repoRoot = dir?.FullName ?? _environment.ContentRootPath;
        return Path.Combine(repoRoot, "docs", "curriculo");
    }

    private static string? ResolveProfessionalTitle(string? generatedTitle, Models.JobOffer job, Models.UserProfile profile, string language)
    {
        var copiedJobTitle = string.IsNullOrWhiteSpace(generatedTitle)
            || NormalizeForCompare(generatedTitle) == NormalizeForCompare(job.Title)
            || NormalizeForCompare(generatedTitle).Contains(NormalizeForCompare(job.Title));
        if (!copiedJobTitle)
        {
            // Titulo conhecido na lingua errada (ex.: headline em
            // portugues num ATS em ingles) e traduzido.
            return AtsProfessionalTitle.Localize(generatedTitle!, language);
        }

        var headline = ExtractHeadlineTitle(profile);
        if (headline is null)
        {
            return AtsProfessionalTitle.DefaultFor(language);
        }

        var localized = AtsProfessionalTitle.Localize(headline, language);
        if (localized == headline && language == AtsLanguageDetector.English)
        {
            // Headline desconhecida e claramente em portugues nao entra
            // num curriculo em ingles: usa o titulo profissional padrao.
            var (portuguese, english) = AtsLanguageDetector.Score(headline);
            if (portuguese > english)
            {
                return AtsProfessionalTitle.DefaultFor(language);
            }
        }

        return localized;
    }

    private static string NormalizeForCompare(string value) =>
        string.Join(" ", value.Trim().ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// Headline do curriculo base: primeira linha util apos o nome, sem
    /// contato e sem cabecalho de secao; o titulo e o trecho antes do
    /// primeiro separador "|" (o resto sao especialidades).
    /// </summary>
    private static string? ExtractHeadlineTitle(Models.UserProfile profile)
    {
        var sectionHeadings = new[]
        {
            "resumo", "summary", "experiência", "experiencia", "experience",
            "competências", "competencias", "skills", "formação", "formacao", "education"
        };

        foreach (var rawLine in profile.RawText.Split('\n'))
        {
            var line = rawLine.Trim().TrimStart('#').Trim().Trim('*').Trim();
            if (line.Length is < 10 or > 200) continue;
            if (!string.IsNullOrWhiteSpace(profile.FullName)
                && NormalizeForCompare(line) == NormalizeForCompare(profile.FullName)) continue;
            if (line.Contains('@') || line.Contains("http", StringComparison.OrdinalIgnoreCase)
                || line.Contains("linkedin", StringComparison.OrdinalIgnoreCase)) continue;
            if (sectionHeadings.Any(h => NormalizeForCompare(line).StartsWith(h))) continue;

            var title = line.Split('|')[0].Trim();
            return title.Length >= 10 ? title : null;
        }

        return null;
    }

    private static string ComputeFingerprint(
        Models.JobOffer job,
        Models.UserProfile profile,
        List<string> qaList,
        List<Models.ProjectMilestone> selectedMilestones)
    {
        var material = string.Join("\n",
            job.Title, job.Company, job.Description, job.RequirementsJson ?? string.Empty,
            profile.Id.ToString(), profile.FullName ?? string.Empty, profile.Email ?? string.Empty, profile.RawText,
            string.Join("\n", qaList),
            string.Join("\n", selectedMilestones.Select(m => $"{m.Id}|{m.Category}|{m.Title}|{m.Description}|{m.Tags}")));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material)));
    }

    private async Task<AtsResumePayload> GenerateTailoredResumeDataAsync(
        Models.JobOffer job,
        Models.UserProfile profile,
        List<string> qaList,
        List<Models.ProjectMilestone> selectedMilestones,
        string format,
        string atsLanguage,
        CancellationToken cancellationToken)
    {
        var isEnglish = atsLanguage == AtsLanguageDetector.English;
        var fluentPhrase = isEnglish ? "Fluent English" : "Inglês fluente";
        var advancedPhrase = isEnglish ? "Advanced English" : "Inglês avançado";
        var requiresFluentEnglish = AtsLanguageDetector.RequiresFluentEnglish(
            job.Title, job.Description, job.RequirementsJson);
        var requiresAdvancedEnglishOnly = !requiresFluentEnglish &&
            AtsLanguageDetector.RequiresAdvancedEnglish(
                job.Title, job.Description, job.RequirementsJson);
        // Nível afirmado no ATS segue o nível exigido e comprovado:
        // vaga só-avançado afirma avançado, nunca fluência (o usuário
        // corrigiu em 2026-12-29 que seu inglês é avançado).
        var englishProficiencyInstruction = requiresFluentEnglish
            ? $"Se a vaga exige inglês fluente e o inventário comprova comunicação diária em inglês em equipes internacionais, escreva exatamente \"{fluentPhrase}\" no resumo e em \"languages\" (a forma no idioma deste currículo, nunca a forma no outro idioma)."
            : requiresAdvancedEnglishOnly
                ? $"A vaga exige inglês avançado (não fluente) e o inventário comprova comunicação diária em inglês em equipes internacionais: escreva exatamente \"{advancedPhrase}\" no resumo e em \"languages\" (a forma no idioma deste currículo). NUNCA afirme fluência (\"Fluent English\"/\"Inglês fluente\") — o nível comprovado do candidato é avançado."
                : "Não afirme inglês avançado nem fluente sem evidência no inventário; inglês básico/intermediário da vaga não vira nível maior no currículo.";
        var titleExample = AtsProfessionalTitle.DefaultFor(atsLanguage);
        var languageInstruction = isEnglish
            ? """
              REGRA OBRIGATÓRIA DE IDIOMA (decidida deterministicamente pelo sistema, não pelo modelo):
              - O idioma deste currículo é INGLÊS: defina "language": "en" e escreva TODO o currículo em INGLÊS — resumo, skills em linguagem natural, bullets, formação, idiomas e "target_title" — mesmo que a vaga esteja em português (vaga em português que exige inglês fluente ou avançado também gera currículo em inglês). Traduza inclusive os marcos selecionados para inglês técnico natural.
              - Termos técnicos e arquiteturais mantêm a grafia exata da vaga; frases em linguagem natural da vaga são traduzidas para o inglês (ex.: "Inglês fluente" vira "Fluent English" e "Inglês avançado" vira "Advanced English" — nunca escreva as formas em português neste currículo).
              """
            : """
              REGRA OBRIGATÓRIA DE IDIOMA (decidida deterministicamente pelo sistema, não pelo modelo):
              - O idioma deste currículo é PORTUGUÊS: defina "language": "pt" e escreva TODO o currículo em PORTUGUÊS — resumo, skills em linguagem natural, bullets, formação, idiomas e "target_title".
              - Termos técnicos e arquiteturais mantêm a grafia exata da vaga; frases em linguagem natural da vaga são traduzidas para o português (ex.: "Fluent English" vira "Inglês fluente" e "Advanced English" vira "Inglês avançado" — nunca escreva as formas em inglês neste currículo).
              """;

        var systemPrompt = $$"""
            Você é um especialista em currículos otimizados para sistemas ATS (Applicant Tracking Systems) seguindo a skill ats-resume-enhancer.
            Adapte o currículo do candidato para a vaga informada usando:
            1) Fatos reais do currículo base e das respostas de ProfileQA.
            2) Os aprendizados/marcos técnicos selecionados pelo candidato (quando fornecidos), integrando-os de forma natural nos bullets das experiências profissionais e/ou em "skills".
            Nunca invente experiências que não estejam no currículo ou nos marcos selecionados.

            {{languageInstruction}}

            REGRAS ATS:
            - Extraia as palavras-chave exatas (hard skills e termos arquiteturais) da vaga alvo.
            - Layout limpo de coluna única, sem gráficos, tabelas complexas ou ícones.
            - Bullet points no formato Ação + Tecnologia + Resultado.
            - NÃO inclua seção de projetos relevantes: o currículo tem apenas resumo, competências, experiências profissionais, formação e idiomas. Aprendizados selecionados entram nos bullets das experiências e/ou em "skills".
            - ORÇAMENTO (recorte rico, alvo de 2 páginas completas, até 3 — nunca 1 página enxuta):
              resumo de 5 a 6 linhas cobrindo os requisitos obrigatórios; entre 24 e {{_budget.MaxSkills}} skills;
              TODAS as experiências profissionais do currículo base entram, em ordem cronológica reversa
              (a triagem automatizada calcula anos de experiência pelas datas — omitir empresas antigas
              faz a carreira parecer mais curta que o resumo afirma). As {{_budget.RelevantExperienceCount}} primeiras
              (mais recentes/relevantes) com 4 a {{_budget.MaxBulletsRelevantExperience}} bullets; as demais com 2 a
              {{_budget.MaxBulletsOtherExperience}} bullets, sempre com resultado mensurável quando o inventário traz um.
            - TERMINOLOGIA EXATA (triagem automatizada da empresa): para cada requisito obrigatório,
              desejável e termo da stack da vaga para o qual o inventário traz evidência, use a grafia
              EXATA da vaga em "skills" e em pelo menos um bullet ou no resumo — incluindo sigla e forma
              expandida quando a vaga usa as duas (ex.: "CI/CD (integração e entrega contínua)",
              "RPA (automação robótica de processos) com UiPath", "APIs REST", "modelagem de dados e
              consultas SQL", "Git e controle de versionamento"). Diferencial desejável que o candidato
              possui (ex.: Python, RPA) entra em skills e em bullet da experiência onde foi usado.
              {{englishProficiencyInstruction}}
            - SEM EVIDÊNCIA, SEM TERMO: requisito sem evidência no inventário não entra, nem como skill
              nem disfarçado em bullet (ex.: se o inventário diz SAP HANA, não escreva SAP S/4HANA;
              AKS, Datadog ou cliente específico só entram se o inventário os afirma).
            - RELEVÂNCIA: dentro de cada experiência, ordene os bullets pelos requisitos da vaga primeiro.
              O perfil é um inventário completo; o currículo enviado é o recorte desta vaga — recorte
              significa priorizar, não esvaziar.
            - "target_title" é o TÍTULO PROFISSIONAL DO CANDIDATO, extraído da headline do currículo base
              e escrito no idioma deste currículo (ex.: "{{titleExample}}").
              NUNCA use o cargo/título da vaga nem o nome da empresa em "target_title".
            - Responda EXCLUSIVAMENTE com JSON válido neste formato:
            {
              "language": "en|pt",
              "full_name": "...",
              "target_title": "...",
              "contact_line": "Email | LinkedIn | Location",
              "summary": "...",
              "skills": ["..."],
              "experiences": [
                {
                  "role": "...",
                  "company": "...",
                  "period": "...",
                  "bullets": ["..."]
                }
              ],
              "education": ["..."],
              "languages": ["..."]
            }
            """;

        var milestonesSection = selectedMilestones.Count == 0
            ? "(nenhum marco adicional selecionado)"
            : string.Join("\n", selectedMilestones.Select(m =>
                $"- [{m.Category}] {m.Title}: {m.Description} (Tags: {m.Tags ?? "-"})"));

        var userPrompt = $"""
            ## Vaga Alvo
            Cargo: {job.Title}
            Empresa: {job.Company}
            Descrição: {job.Description}
            Requisitos extraídos: {job.RequirementsJson ?? "(não disponível)"}

            ## Currículo Base do Candidato
            Nome: {profile.FullName ?? "(extrair do texto)"}
            Email: {profile.Email ?? "(extrair do texto)"}
            Texto completo:
            {profile.RawText}

            ## Respostas Complementares (ProfileQA)
            {(qaList.Count == 0 ? "(nenhuma)" : string.Join("\n", qaList))}

            ## Aprendizados / Marcos Técnicos Selecionados para Injetar (ProjectMilestones)
            {milestonesSection}
            """;

        var operation = format switch
        {
            "preview" => "AtsResumePreview",
            "docx" => "AtsResumeDocx",
            _ => "AtsResumePdf"
        };
        var sw = Stopwatch.StartNew();
        ChatResponse response;
        try
        {
            response = await _chatClient.GetResponseAsync(
                [
                    new ChatMessage(ChatRole.System, systemPrompt),
                    new ChatMessage(ChatRole.User, userPrompt)
                ],
                new ChatOptions { ResponseFormat = ChatResponseFormat.Json },
                cancellationToken);
        }
        catch (Exception ex)
        {
            await AiExecutionLogger.LogAsync(_dbContext, operation, job.Id, null, sw.ElapsedMilliseconds, false, ex.Message, cancellationToken);
            throw;
        }

        await AiExecutionLogger.LogAsync(_dbContext, operation, job.Id, response, sw.ElapsedMilliseconds, true, null, cancellationToken);

        var cleaned = JsonCleanupHelper.StripMarkdownCodeFence(response.Text ?? string.Empty);
        var node = System.Text.Json.Nodes.JsonNode.Parse(cleaned);
        // O idioma detectado manda: campo "language" e frases de nível
        // de inglês na forma certa, mesmo se o modelo desobedecer.
        AtsLanguageEnforcer.ForceLanguage(node, atsLanguage);
        var problems = AtsPayloadValidator.Validate(node);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                "O modelo devolveu um currículo ATS incompleto (" +
                string.Join(", ", problems) +
                "). Nada foi salvo; tente regenerar.");
        }

        AtsBudgetEnforcer.Apply(node, _budget);
        // Triagem automatizada: termo da stack com evidência no inventário
        // não pode ficar fora do recorte por escolha do modelo.
        AtsKeywordEnforcer.EnsureStackKeywords(node, job.RequirementsJson, profile.RawText, _budget, atsLanguage);
        AtsUnevidencedSkillStripper.Strip(node, job.RequirementsJson, profile.RawText);
        if (requiresFluentEnglish)
        {
            AtsLanguageEnforcer.EnsureFluentEnglish(node, atsLanguage, profile.RawText);
        }
        else if (requiresAdvancedEnglishOnly)
        {
            // Garante "Advanced English" e rebaixa fluência inventada.
            AtsLanguageEnforcer.EnsureAdvancedEnglish(node, atsLanguage, profile.RawText);
        }
        return JsonSerializer.Deserialize<AtsResumePayload>(node?.ToJsonString() ?? cleaned, JsonOptions)
            ?? throw new InvalidOperationException("Não foi possível gerar o currículo ATS em JSON válido.");
    }

    private static string BuildAtsHtml(AtsResumePayload data)
    {
        var isEn = string.Equals(data.Language, "en", StringComparison.OrdinalIgnoreCase);

        var lblSummary = isEn ? "SUMMARY" : "RESUMO PROFISSIONAL";
        var lblSkills = isEn ? "CORE SKILLS" : "COMPETÊNCIAS E TECNOLOGIAS";
        var lblExperience = isEn ? "PROFESSIONAL EXPERIENCE" : "EXPERIÊNCIA PROFISSIONAL";
        var lblEducation = isEn ? "EDUCATION" : "FORMAÇÃO ACADÊMICA";
        var lblLanguages = isEn ? "LANGUAGES" : "IDIOMAS";

        var sb = new StringBuilder();
        sb.Append($$"""
            <!DOCTYPE html>
            <html lang="{{(isEn ? "en" : "pt-BR")}}">
            <head>
              <meta charset="UTF-8" />
              <style>
                @page { size: A4; margin: 14mm 15mm; }
                * { box-sizing: border-box; }
                body {
                  margin: 0;
                  font-family: Arial, Helvetica, sans-serif;
                  color: #111827;
                  font-size: 10.5px;
                  line-height: 1.45;
                  background: #ffffff;
                }
                .header {
                  border-bottom: 1.5px solid #111827;
                  padding-bottom: 8px;
                  margin-bottom: 12px;
                }
                .name { margin: 0; font-size: 19px; font-weight: 700; letter-spacing: 0.2px; }
                .target-title { margin: 2px 0 4px 0; font-size: 11.5px; font-weight: 600; color: #374151; }
                .contact { margin: 0; font-size: 9.8px; color: #4b5563; }
                h2 {
                  margin: 12px 0 5px 0;
                  font-size: 11px;
                  font-weight: 700;
                  letter-spacing: 0.6px;
                  border-bottom: 1px solid #d1d5db;
                  padding-bottom: 2px;
                  color: #111827;
                }
                p { margin: 0 0 6px 0; }
                .exp-item { margin-bottom: 9px; break-inside: avoid; }
                .exp-header { display: flex; justify-content: space-between; align-items: baseline; font-weight: 700; font-size: 10.8px; }
                .exp-company { font-weight: 600; color: #374151; margin-bottom: 3px; }
                ul { margin: 2px 0 0 0; padding-left: 16px; }
                li { margin-bottom: 2.5px; }
              </style>
            </head>
            <body>
              <div class="header">
                <h1 class="name">{{Esc(data.FullName)}}</h1>
                {{(string.IsNullOrWhiteSpace(data.TargetTitle) ? "" : $"<p class=\"target-title\">{Esc(data.TargetTitle)}</p>")}}
                {{(string.IsNullOrWhiteSpace(data.ContactLine) ? "" : $"<p class=\"contact\">{Esc(data.ContactLine)}</p>")}}
              </div>
            """);

        if (!string.IsNullOrWhiteSpace(data.Summary))
            sb.Append($"<h2>{lblSummary}</h2><p>{Esc(data.Summary)}</p>");

        if (data.Skills.Count > 0)
            sb.Append($"<h2>{lblSkills}</h2><p>{Esc(string.Join(" · ", data.Skills))}</p>");

        if (data.Experiences.Count > 0)
        {
            sb.Append($"<h2>{lblExperience}</h2>");
            foreach (var exp in data.Experiences)
            {
                sb.Append("<div class=\"exp-item\">");
                sb.Append($"<div class=\"exp-header\"><span>{Esc(exp.Role)}</span><span>{Esc(exp.Period)}</span></div>");
                if (!string.IsNullOrWhiteSpace(exp.Company))
                    sb.Append($"<div class=\"exp-company\">{Esc(exp.Company)}</div>");
                if (exp.Bullets.Count > 0)
                {
                    sb.Append("<ul>");
                    foreach (var b in exp.Bullets) sb.Append($"<li>{Esc(b)}</li>");
                    sb.Append("</ul>");
                }
                sb.Append("</div>");
            }
        }


        if (data.Education.Count > 0)
        {
            sb.Append($"<h2>{lblEducation}</h2><ul>");
            foreach (var edu in data.Education) sb.Append($"<li>{Esc(edu)}</li>");
            sb.Append("</ul>");
        }

        if (data.Languages.Count > 0)
            sb.Append($"<h2>{lblLanguages}</h2><p>{Esc(string.Join(" · ", data.Languages))}</p>");

        sb.Append("</body></html>");
        return sb.ToString();
    }

    private static byte[] BuildAtsDocx(AtsResumePayload data)
    {
        var isEn = string.Equals(data.Language, "en", StringComparison.OrdinalIgnoreCase);

        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document, true))
        {
            var mainPart = doc.AddMainDocumentPart();
            mainPart.Document = new Document();
            var body = mainPart.Document.AppendChild(new Body());

            body.AppendChild(CreateParagraph(data.FullName, bold: true, fontSizeHalfPts: "34"));
            if (!string.IsNullOrWhiteSpace(data.TargetTitle))
                body.AppendChild(CreateParagraph(data.TargetTitle, bold: true, fontSizeHalfPts: "22"));
            if (!string.IsNullOrWhiteSpace(data.ContactLine))
                body.AppendChild(CreateParagraph(data.ContactLine, bold: false, fontSizeHalfPts: "19"));

            if (!string.IsNullOrWhiteSpace(data.Summary))
            {
                body.AppendChild(CreateSectionHeading(isEn ? "SUMMARY" : "RESUMO PROFISSIONAL"));
                body.AppendChild(CreateParagraph(data.Summary));
            }

            if (data.Skills.Count > 0)
            {
                body.AppendChild(CreateSectionHeading(isEn ? "CORE SKILLS" : "COMPETÊNCIAS E TECNOLOGIAS"));
                body.AppendChild(CreateParagraph(string.Join(" | ", data.Skills)));
            }

            if (data.Experiences.Count > 0)
            {
                body.AppendChild(CreateSectionHeading(isEn ? "PROFESSIONAL EXPERIENCE" : "EXPERIÊNCIA PROFISSIONAL"));
                foreach (var exp in data.Experiences)
                {
                    var header = string.IsNullOrWhiteSpace(exp.Period) ? exp.Role : $"{exp.Role} ({exp.Period})";
                    body.AppendChild(CreateParagraph(header, bold: true));
                    if (!string.IsNullOrWhiteSpace(exp.Company))
                        body.AppendChild(CreateParagraph(exp.Company, bold: false));
                    foreach (var b in exp.Bullets)
                        body.AppendChild(CreateParagraph($"• {b}"));
                }
            }


            if (data.Education.Count > 0)
            {
                body.AppendChild(CreateSectionHeading(isEn ? "EDUCATION" : "FORMAÇÃO ACADÊMICA"));
                foreach (var edu in data.Education)
                    body.AppendChild(CreateParagraph($"• {edu}"));
            }

            if (data.Languages.Count > 0)
            {
                body.AppendChild(CreateSectionHeading(isEn ? "LANGUAGES" : "IDIOMAS"));
                body.AppendChild(CreateParagraph(string.Join(" | ", data.Languages)));
            }

            mainPart.Document.Save();
        }

        return ms.ToArray();
    }

    private static Paragraph CreateSectionHeading(string title) =>
        CreateParagraph(title, bold: true, fontSizeHalfPts: "22", spaceBefore: "160", spaceAfter: "60");

    private static Paragraph CreateParagraph(
        string text,
        bool bold = false,
        string fontSizeHalfPts = "20",
        string spaceBefore = "0",
        string spaceAfter = "60")
    {
        var runProps = new RunProperties(
            new RunFonts { Ascii = "Arial", HighAnsi = "Arial" },
            new FontSize { Val = fontSizeHalfPts });
        if (bold) runProps.AppendChild(new Bold());

        var run = new Run(runProps, new Text(text) { Space = SpaceProcessingModeValues.Preserve });
        var pProps = new ParagraphProperties(
            new SpacingBetweenLines { Before = spaceBefore, After = spaceAfter });

        return new Paragraph(pProps, run);
    }

    private static string Esc(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

    private static string SanitizeFileName(string input)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(input.Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray());
        return Regex.Replace(cleaned, "_+", "_").Trim('_');
    }

    private static async Task<byte[]> RenderHtmlToPdfAsync(string html)
    {
        using var playwright = await Playwright.CreateAsync();

        IBrowser browser;
        try
        {
            browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
        }
        catch
        {
            browser = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Channel = "msedge",
                Headless = true
            });
        }

        await using (browser)
        {
            var page = await browser.NewPageAsync();
            await page.SetContentAsync(html, new PageSetContentOptions { WaitUntil = WaitUntilState.NetworkIdle });
            return await page.PdfAsync(new PagePdfOptions
            {
                Format = "A4",
                PrintBackground = true,
                Margin = new Margin { Top = "14mm", Bottom = "14mm", Left = "15mm", Right = "15mm" }
            });
        }
    }

    private sealed class AtsResumePayload
    {
        public string Language { get; set; } = "pt";

        [JsonPropertyName("full_name")]
        public string FullName { get; set; } = string.Empty;

        [JsonPropertyName("target_title")]
        public string? TargetTitle { get; set; }

        [JsonPropertyName("contact_line")]
        public string? ContactLine { get; set; }

        public string? Summary { get; set; }
        public List<string> Skills { get; set; } = [];
        public List<ExperienceItem> Experiences { get; set; } = [];
        public List<ProjectItem> Projects { get; set; } = [];
        public List<string> Education { get; set; } = [];
        public List<string> Languages { get; set; } = [];
    }

    private sealed class ExperienceItem
    {
        public string Role { get; set; } = string.Empty;
        public string? Company { get; set; }
        public string? Period { get; set; }
        public List<string> Bullets { get; set; } = [];
    }

    private sealed class ProjectItem
    {
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
    }
}
