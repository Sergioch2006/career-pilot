using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CareerPilot.Api.Services;

/// <summary>
/// Guarda determinística do plano de estudos: o exame AZ-204 foi
/// aposentado pela Microsoft em 31/07/2026 e substituído pelo AI-200
/// (Azure AI Cloud Developer Associate). Modelos com conhecimento
/// desatualizado ainda sugerem a trilha antiga; esta guarda reescreve
/// qualquer sugestão de AZ-204 dentro de "gaps_e_estudos" antes de a
/// análise ser persistida, sem tocar nos requisitos extraídos da vaga.
/// </summary>
public static partial class RetiredCertificationGuard
{
    public const string Replacement =
        "AI-200 (Azure AI Cloud Developer Associate; o AZ-204 foi aposentado em 31/07/2026)";

    [GeneratedRegex(@"\bAZ[-\s]?204\b(\s+ou equivalente)?", RegexOptions.IgnoreCase)]
    private static partial Regex Az204Pattern();

    public static string ApplyToAnalysisJson(string analysisJson)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(analysisJson); }
        catch { return analysisJson; }

        if (root is not JsonObject obj ||
            obj["gaps_e_estudos"] is not JsonArray gaps)
        {
            return analysisJson;
        }

        var changed = false;
        for (var i = 0; i < gaps.Count; i++)
        {
            if (gaps[i] is JsonValue value &&
                value.TryGetValue<string>(out var text) &&
                Az204Pattern().IsMatch(text))
            {
                gaps[i] = Az204Pattern().Replace(text, Replacement);
                changed = true;
            }
            else
            {
                changed |= RewriteNode(gaps[i]);
            }
        }

        return changed ? obj.ToJsonString() : analysisJson;
    }

    private static bool RewriteNode(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                var changed = false;
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (obj[key] is JsonValue value &&
                        value.TryGetValue<string>(out var text) &&
                        Az204Pattern().IsMatch(text))
                    {
                        obj[key] = Az204Pattern().Replace(text, Replacement);
                        changed = true;
                    }
                    else
                    {
                        changed |= RewriteNode(obj[key]);
                    }
                }
                return changed;
            case JsonArray array:
                var any = false;
                for (var i = 0; i < array.Count; i++)
                {
                    if (array[i] is JsonValue value &&
                        value.TryGetValue<string>(out var text) &&
                        Az204Pattern().IsMatch(text))
                    {
                        array[i] = Az204Pattern().Replace(text, Replacement);
                        any = true;
                    }
                    else
                    {
                        any |= RewriteNode(array[i]);
                    }
                }
                return any;
            default:
                return false;
        }
    }
}
