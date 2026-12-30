using System.Text.Json;
using System.Text.Json.Nodes;

namespace CareerPilot.Api.Services;

/// <summary>
/// Relatório de cobertura do recorte ATS (Fase 7.3), determinístico e sem
/// chamada de IA: quais termos da stack da vaga aparecem no currículo
/// gerado, tamanhos do recorte e seleção de ProfileQA. Termo ausente
/// informa — pode ser gap real — e nunca bloqueia o download.
/// </summary>
public record AtsCoverageReport(
    int KeywordsTotal,
    int KeywordsPresent,
    IReadOnlyList<string> MissingKeywords,
    int SkillsCount,
    int ExperiencesCount,
    int BulletsCount,
    int ProjectsCount,
    int ProfileQaSelected,
    int ProfileQaTotal,
    // Termos da stack ausentes do recorte mas com evidência no inventário:
    // são omissões do recorte (corrigíveis), não gaps reais.
    IReadOnlyList<string> MissingButInInventory,
    // Pre-checagem consultiva de evidencia (Kev) dos termos ausentes sem
    // evidencia exata no inventario; null quando nao executada/sem termos.
    // Advisory: nunca bloqueia nem altera os campos deterministicos acima.
    EvidenceAdvisoryReport? EvidenceAdvisory = null
);

public static class AtsCoverageCalculator
{
    public static AtsCoverageReport Calculate(
        string? requirementsJson,
        string? atsResumeJson,
        int profileQaSelected,
        int profileQaTotal,
        string? inventoryText = null)
    {
        var keywords = ExtractStackKeywords(requirementsJson);
        // Payload serializado escapa acentos (\uXXXX): decodificar
        // antes de comparar, senão "Microsserviços" presente no
        // recorte era reportado como ausente.
        var payloadText = AtsTermEquivalents.NormalizeJsonText(atsResumeJson);

        var missing = keywords
            .Where(keyword => !IsPresent(keyword, payloadText))
            .ToList();

        var inventory = ProfileQaSelector.Normalize(inventoryText ?? string.Empty);
        var missingButInInventory = inventory.Length == 0
            ? []
            : missing.Where(keyword => HasInventoryEvidence(keyword, inventory)).ToList();

        var (skills, experiences, bullets, projects) = CountPayload(atsResumeJson);
        return new AtsCoverageReport(
            keywords.Count,
            keywords.Count - missing.Count,
            missing,
            skills,
            experiences,
            bullets,
            projects,
            profileQaSelected,
            profileQaTotal,
            missingButInInventory);
    }

    internal static List<string> ExtractStackKeywords(string? requirementsJson)
    {
        var keywords = new List<string>();
        if (string.IsNullOrWhiteSpace(requirementsJson)) return keywords;
        try
        {
            using var doc = JsonDocument.Parse(requirementsJson);
            if (doc.RootElement.TryGetProperty("stack", out var stack) &&
                stack.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in stack.EnumerateArray())
                {
                    var term = item.GetString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(term) &&
                        !keywords.Contains(term, StringComparer.OrdinalIgnoreCase))
                    {
                        keywords.Add(term);
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Requisitos corrompidos: relatório sem palavras-chave.
        }

        return keywords;
    }

    /// <summary>
    /// Evidência no inventário: termo exato, ou todos os tokens
    /// significativos presentes (ex.: "EF Core" com "Entity Framework
    /// Core" não conta; "Azure Service Bus" com os três tokens conta).
    /// </summary>
    internal static bool HasInventoryEvidence(string keyword, string normalizedInventory)
    {
        if (normalizedInventory.Contains(ProfileQaSelector.Normalize(keyword))) return true;
        // Evidência na forma do outro idioma também conta ("Fluent
        // English" no inventário evidencia "Inglês fluente" da vaga).
        if (AtsTermEquivalents.IsPresentIn(keyword, normalizedInventory)) return true;
        return AtsTermEquivalents.AllTokensPresent(keyword, normalizedInventory);
    }

    private static bool IsPresent(string keyword, string normalizedPayload)
    {
        var normalizedKeyword = ProfileQaSelector.Normalize(keyword);
        if (normalizedPayload.Contains(normalizedKeyword)) return true;
        // Frase natural no outro idioma conta como presença:
        // "Fluent English" no ATS em inglês cobre "Inglês fluente"
        // da vaga em português (e vice-versa).
        if (AtsTermEquivalents.IsPresentIn(keyword, normalizedPayload)) return true;

        // Termo composto ("Azure Service Bus"): presente se todos os
        // tokens significativos aparecem no recorte, em qualquer
        // idioma ("Ferramentas de IA (...)" x "AI tools (...)").
        return AtsTermEquivalents.AllTokensPresent(keyword, normalizedPayload);
    }

    private static (int Skills, int Experiences, int Bullets, int Projects) CountPayload(
        string? atsResumeJson)
    {
        if (string.IsNullOrWhiteSpace(atsResumeJson)) return (0, 0, 0, 0);
        try
        {
            var root = JsonNode.Parse(atsResumeJson) as JsonObject;
            if (root is null) return (0, 0, 0, 0);
            // O payload serializado mistura camelCase (JsonPropertyName) e
            // PascalCase (propriedades sem atributo): aceitar os dois.
            var skills = CountArray(root, "skills", "Skills");
            var projects = CountArray(root, "projects", "Projects");
            var experiences = (root["experiences"] ?? root["Experiences"]) as JsonArray;
            var bullets = experiences?
                .OfType<JsonObject>()
                .Sum(e => CountArray(e, "bullets", "Bullets")) ?? 0;
            return (skills, experiences?.Count ?? 0, bullets, projects);
        }
        catch (JsonException)
        {
            return (0, 0, 0, 0);
        }
    }

    private static int CountArray(JsonObject root, string lower, string pascal) =>
        ((root[lower] ?? root[pascal]) as JsonArray)?.Count ?? 0;
}
