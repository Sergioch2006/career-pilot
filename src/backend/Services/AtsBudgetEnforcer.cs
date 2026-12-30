using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using CareerPilot.Api.Models;
using CareerPilot.Api.Options;

namespace CareerPilot.Api.Services;
/// <summary>
/// Truncamento determinístico do payload ATS: o LLM propõe, o código
/// garante o teto. Retorna a lista de cortes aplicados (para o
/// relatório de cobertura da Fase 7.3).
/// </summary>
public static class AtsBudgetEnforcer
{
    public static IReadOnlyList<string> Apply(JsonNode? payload, AtsBudgetOptions budget)
    {
        var cuts = new List<string>();
        if (payload is not JsonObject root) return cuts;

        TrimArray(root, "skills", budget.MaxSkills, "skills", cuts);
        TrimArray(root, "projects", budget.MaxProjects, "projetos", cuts);

        if (root["experiences"] is JsonArray experiences)
        {
            for (var i = 0; i < experiences.Count; i++)
            {
                if (experiences[i] is not JsonObject experience) continue;
                var limit = i < budget.RelevantExperienceCount
                    ? budget.MaxBulletsRelevantExperience
                    : budget.MaxBulletsOtherExperience;
                if (experience["bullets"] is JsonArray bullets && bullets.Count > limit)
                {
                    var role = experience["role"]?.GetValue<string>() ?? $"experiência {i + 1}";
                    cuts.Add($"bullets de '{role}': {bullets.Count} -> {limit}");
                    while (bullets.Count > limit) bullets.RemoveAt(bullets.Count - 1);
                }
            }
        }

        return cuts;
    }

    private static void TrimArray(
        JsonObject root, string key, int limit, string label, List<string> cuts)
    {
        if (root[key] is JsonArray array && array.Count > limit)
        {
            cuts.Add($"{label}: {array.Count} -> {limit}");
            while (array.Count > limit) array.RemoveAt(array.Count - 1);
        }
    }
}

/// <summary>
/// Seleção determinística das ProfileQA para o ATS de uma vaga
/// (Fase 7.2): promovidas da preparação sempre entram; as demais são
/// ranqueadas por interseção de termos com a descrição/requisitos da
/// vaga, com teto. Sem LLM novo.
/// </summary>
public static class ProfileQaSelector
{
    public static IReadOnlyList<ProfileQA> Select(
        IReadOnlyList<ProfileQA> answered,
        string jobText,
        int max)
    {
        if (answered.Count <= max) return answered;

        var jobTerms = Terms(jobText);
        var promoted = answered
            .Where(q => q.Category == "prep-promotion")
            .ToList();
        var rest = answered
            .Where(q => q.Category != "prep-promotion")
            .Select(q => (Qa: q, Score: Terms($"{q.Category} {q.Question} {q.Answer}")
                .Count(term => jobTerms.Contains(term))))
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Qa.Id)
            .Select(x => x.Qa)
            .ToList();

        var selected = promoted
            .Concat(rest)
            .Take(Math.Max(max, promoted.Count))
            .OrderBy(q => q.Id)
            .ToList();
        return selected;
    }

    internal static HashSet<string> Terms(string? text)
    {
        var terms = new HashSet<string>();
        if (string.IsNullOrWhiteSpace(text)) return terms;
        var normalized = Normalize(text);
        foreach (var token in normalized.Split(
                     [' ', '\n', '\r', '\t', ',', '.', ';', ':', '(', ')', '[', ']',
                      '{', '}', '/', '\\', '|', '-', '_', '"', '\'', '=', '>', '<'],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Length >= 3) terms.Add(token);
        }

        return terms;
    }

    internal static string Normalize(string text)
    {
        var decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(ch);
            }
        }

        return builder.ToString();
    }
}

/// <summary>
/// Garantia determinística para triagem automatizada (ATS da empresa):
/// termo da stack da vaga que tem evidência no inventário mas ficou fora
/// do recorte entra em "skills" com a grafia exata da vaga (frase em
/// linguagem natural, na forma do idioma do currículo). Termo sem
/// evidência nunca é injetado (gap real continua fora). Respeita o teto
/// de skills; retorna os termos injetados.
/// </summary>
public static class AtsKeywordEnforcer
{
    public static IReadOnlyList<string> EnsureStackKeywords(
        JsonNode? payload,
        string? requirementsJson,
        string? inventoryText,
        AtsBudgetOptions budget,
        string? language = null)
    {
        var injected = new List<string>();
        if (payload is not JsonObject root) return injected;
        if (string.IsNullOrWhiteSpace(inventoryText)) return injected;

        var keywords = AtsCoverageCalculator.ExtractStackKeywords(requirementsJson);
        if (keywords.Count == 0) return injected;

        var payloadText = AtsTermEquivalents.NormalizeJsonText(root.ToJsonString());
        var inventory = ProfileQaSelector.Normalize(inventoryText);

        if (root["skills"] is not JsonArray skills)
        {
            skills = [];
            root["skills"] = skills;
        }

        // Frase natural entra na forma do idioma do currículo
        // ("Inglês fluente" da vaga vira "Fluent English" no ATS em
        // inglês); termo técnico mantém a grafia exata da vaga.
        var resumeLanguage = language
            ?? root["language"]?.GetValue<string>()
            ?? AtsLanguageDetector.Portuguese;

        foreach (var keyword in keywords)
        {
            if (skills.Count >= budget.MaxSkills) break;
            var localized = AtsTermEquivalents.LocalizedForm(keyword, resumeLanguage);
            if (payloadText.Contains(ProfileQaSelector.Normalize(keyword)) ||
                AtsTermEquivalents.IsPresentIn(keyword, payloadText) ||
                AtsTermEquivalents.AllTokensPresent(keyword, payloadText)) continue;
            if (!AtsCoverageCalculator.HasInventoryEvidence(keyword, inventory) &&
                !AtsCoverageCalculator.HasInventoryEvidence(localized, inventory)) continue;
            skills.Add(localized);
            injected.Add(localized);
            payloadText += " " + ProfileQaSelector.Normalize(localized);
        }

        return injected;
    }
}

/// <summary>
/// Guarda de sanidade do payload ATS: modelo fraco/truncado que devolve
/// currículo vazio não pode sobrescrever o cache nem virar PDF. Retorna
/// os problemas encontrados; vazio = payload utilizável.
/// </summary>
public static class AtsPayloadValidator
{
    public static IReadOnlyList<string> Validate(JsonNode? payload)
    {
        var problems = new List<string>();
        if (payload is not JsonObject root)
        {
            problems.Add("payload não é um objeto JSON");
            return problems;
        }

        if (Count(root, "skills", "Skills") == 0) problems.Add("skills vazio");
        if (Count(root, "experiences", "Experiences") == 0) problems.Add("experiences vazio");
        var summary = (root["summary"] ?? root["Summary"])?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(summary)) problems.Add("summary vazio");
        return problems;
    }

    private static int Count(JsonObject root, string lower, string pascal) =>
        ((root[lower] ?? root[pascal]) as JsonArray)?.Count ?? 0;
}

/// <summary>
/// O modelo às vezes copia diferenciais da vaga para "skills" mesmo sem
/// evidência (ex.: AKS, Datadog, SAP S/4HANA). Skill técnica (sigla,
/// termo com dígito ou palavra única capitalizada) que aparece nos
/// requisitos mas não no inventário é removida; se o inventário traz a
/// variante real (SAP HANA), o texto é corrigido para ela. Frases
/// genéricas de prática ("controle de versionamento", "Inglês fluente")
/// não são removidas — são evidenciadas pelo contexto.
/// </summary>
public static class AtsUnevidencedSkillStripper
{
    public static IReadOnlyList<string> Strip(
        JsonNode? payload,
        string? requirementsJson,
        string? inventoryText)
    {
        var stripped = new List<string>();
        if (payload is not JsonObject root) return stripped;
        if (string.IsNullOrWhiteSpace(requirementsJson) ||
            string.IsNullOrWhiteSpace(inventoryText)) return stripped;
        if (root["skills"] is not JsonArray skills) return stripped;

        var requirements = ProfileQaSelector.Normalize(requirementsJson);
        var inventory = ProfileQaSelector.Normalize(inventoryText);

        for (var i = skills.Count - 1; i >= 0; i--)
        {
            var skill = skills[i]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(skill)) continue;
            var normalized = ProfileQaSelector.Normalize(skill);
            if (inventory.Contains(normalized)) continue;
            if (!requirements.Contains(normalized) &&
                !RequirementMentionsSkill(normalized, requirements)) continue;
            if (!LooksLikeTechTerm(skill)) continue;

            skills.RemoveAt(i);
            stripped.Add(skill);
            ReplaceWithInventoryVariant(root, skill, inventoryText, inventory);
        }

        return stripped;
    }

    private static bool RequirementMentionsSkill(string normalizedSkill, string requirements)
    {
        // "Azure Kubernetes Service (AKS)" nos requisitos como
        // "Experiência com Azure Kubernetes Service (AKS)".
        return requirements.Contains(normalizedSkill);
    }

    private static bool LooksLikeTechTerm(string skill)
    {
        if (skill.Any(char.IsDigit)) return true;
        var words = skill.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => w.Length >= 2 && w.All(c => !char.IsLetter(c) || char.IsUpper(c)) &&
                           w.Any(char.IsLetter))) return true; // sigla: AKS, RPA
        return words.Length == 1 && char.IsUpper(skill[0]); // Datadog, Kafka
    }

    private static void ReplaceWithInventoryVariant(
        JsonObject root, string strippedSkill, string inventoryText, string normalizedInventory)
    {
        // SAP S/4HANA -> SAP HANA quando o inventário afirma a variante.
        var tokens = strippedSkill.Split(
            [' ', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length < 2) return;
        var last = tokens[^1]
            .Split(['/', '-', '_'], StringSplitOptions.RemoveEmptyEntries)
            .Select(part => new string(part.SkipWhile(c => !char.IsLetter(c)).ToArray()))
            .OrderByDescending(part => part.Length)
            .FirstOrDefault() ?? string.Empty;
        if (last.Length < 3) return;
        var variant = $"{tokens[0]} {last}";
        if (!normalizedInventory.Contains(ProfileQaSelector.Normalize(variant))) return;
        ReplaceInStrings(root, strippedSkill, variant);
    }

    private static void ReplaceInStrings(JsonNode node, string from, string to)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (obj[key] is JsonValue value &&
                        value.TryGetValue<string>(out var text) &&
                        text.Contains(from, StringComparison.OrdinalIgnoreCase))
                    {
                        obj[key] = text.Replace(from, to, StringComparison.OrdinalIgnoreCase);
                    }
                    else if (obj[key] is not null)
                    {
                        ReplaceInStrings(obj[key]!, from, to);
                    }
                }
                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    if (array[i] is JsonValue value &&
                        value.TryGetValue<string>(out var text) &&
                        text.Contains(from, StringComparison.OrdinalIgnoreCase))
                    {
                        array[i] = text.Replace(from, to, StringComparison.OrdinalIgnoreCase);
                    }
                    else if (array[i] is not null)
                    {
                        ReplaceInStrings(array[i]!, from, to);
                    }
                }
                break;
        }
    }
}
