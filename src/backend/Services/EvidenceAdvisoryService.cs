using CareerPilot.Api.Options;
using CareerPilot.Api.Telemetry;
using Microsoft.Extensions.Options;

namespace CareerPilot.Api.Services;

/// <summary>Veredito consultivo por termo: evidenced | not_evidenced | unavailable.</summary>
public record EvidenceAdvisoryItem(string Term, double? Probability, string Verdict);

/// <summary>
/// Pré-checagem consultiva de evidência no inventário (Kev): quais termos da
/// vaga têm evidência semântica no inventário, além do casamento exato
/// determinístico. Advisory apenas — nunca bloqueia download, nunca rejeita
/// vaga e nunca inventa skill: quem decide é o fluxo determinístico/LLM e o
/// o usuário. Sem Kev, Available=false com o motivo e itens "unavailable".
/// </summary>
public record EvidenceAdvisoryReport(
    string Provider,
    bool Available,
    string? Reason,
    IReadOnlyList<EvidenceAdvisoryItem> Items);

public interface IEvidenceAdvisoryService
{
    Task<EvidenceAdvisoryReport> CheckAsync(
        string inventoryText,
        IReadOnlyList<string> terms,
        CancellationToken cancellationToken = default);
}

public class EvidenceAdvisoryService : IEvidenceAdvisoryService
{
    private readonly IDecisionProvider _provider;
    private readonly DecisionOptions _options;
    private readonly ILogger<EvidenceAdvisoryService>? _logger;

    public EvidenceAdvisoryService(
        IDecisionProvider provider,
        IOptions<DecisionOptions>? options = null,
        ILogger<EvidenceAdvisoryService>? logger = null)
    {
        _provider = provider;
        _options = options?.Value ?? new DecisionOptions();
        _logger = logger;
    }

    public async Task<EvidenceAdvisoryReport> CheckAsync(
        string inventoryText,
        IReadOnlyList<string> terms,
        CancellationToken cancellationToken = default)
    {
        var selected = terms
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(1, _options.MaxEvidenceTerms))
            .ToList();

        if (selected.Count == 0)
        {
            return new EvidenceAdvisoryReport(_provider.ProviderName, false, "no_terms", []);
        }

        var state = BuildState(inventoryText, selected);
        // Fraseologia do eval 2026-12-28 (evidência 17/17).
        var questions = selected
            .Select((term, index) => new DecisionQuestion(
                $"q{index}",
                DecisionQuestionType.Noul,
                $"Does the inventory evidence experience with {term}?"))
            .ToList();

        var result = await _provider.DecideAsync(state, questions, cancellationToken);

        var items = new List<EvidenceAdvisoryItem>(selected.Count);
        for (var i = 0; i < selected.Count; i++)
        {
            var policy = DecisionPolicy.EvaluateEvidence(result, $"q{i}");
            items.Add(policy.Verdict switch
            {
                DecisionVerdict.Accepted => new EvidenceAdvisoryItem(
                    selected[i], policy.Probability,
                    policy.Value == true ? "evidenced" : "not_evidenced"),
                _ => new EvidenceAdvisoryItem(selected[i], policy.Probability, "unavailable")
            });

            if (policy.Verdict == DecisionVerdict.NeedsFallback)
            {
                CareerPilotTelemetry.RecordDecisionFallback(_provider.ProviderName, policy.Reason);
            }
        }

        _logger?.LogInformation(
            "Evidence advisory via {Provider}: available={Available} reason={Reason} terms={TermCount} evidenced={EvidencedCount}.",
            _provider.ProviderName, result.Available, result.UnavailableReason ?? "-",
            selected.Count, items.Count(i => i.Verdict == "evidenced"));

        return new EvidenceAdvisoryReport(
            _provider.ProviderName, result.Available, result.UnavailableReason, items);
    }

    /// <summary>
    /// Excerto focado do inventário: parágrafos com maior sobreposição de
    /// tokens com os termos, até MaxStateChars, na ordem original. O
    /// inventário inteiro é lento demais no Kev (latência medida ~20
    /// ms/token) e a evidência de um termo mora em poucos parágrafos.
    /// Sem sobreposição alguma, usa o início do inventário (headline/skills).
    /// </summary>
    internal string BuildState(string inventoryText, IReadOnlyList<string> terms)
    {
        var text = inventoryText ?? string.Empty;
        var max = Math.Max(500, _options.MaxStateChars);
        if (text.Length <= max)
        {
            return $"Candidate inventory:\n{text}";
        }

        var termTokens = terms
            .SelectMany(term => Tokenize(term))
            .Where(token => token.Length >= 3)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var paragraphs = text
            .Split(['\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(paragraph => paragraph.Trim())
            .Where(paragraph => paragraph.Length > 0)
            .Select((paragraph, index) => (paragraph, index, score: Score(paragraph, termTokens)))
            .ToList();

        var selected = new List<(string paragraph, int index)>();
        var total = 0;
        foreach (var candidate in paragraphs
                     .Where(p => p.score > 0)
                     .OrderByDescending(p => p.score)
                     .ThenBy(p => p.index))
        {
            if (total + candidate.paragraph.Length > max && selected.Count > 0)
            {
                continue;
            }

            selected.Add((candidate.paragraph, candidate.index));
            total += candidate.paragraph.Length + 1;
            if (total >= max) break;
        }

        if (selected.Count == 0)
        {
            return $"Candidate inventory:\n{text[..max]}";
        }

        var excerpt = string.Join("\n", selected.OrderBy(s => s.index).Select(s => s.paragraph));
        if (excerpt.Length > max) excerpt = excerpt[..max];
        return $"Candidate inventory (excerpt):\n{excerpt}";
    }

    private static int Score(string paragraph, HashSet<string> termTokens)
    {
        if (termTokens.Count == 0) return 0;
        var tokens = Tokenize(paragraph).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return termTokens.Count(tokens.Contains);
    }

    private static IEnumerable<string> Tokenize(string text) =>
        text.Split(
                [' ', '\t', '\r', ',', ';', ':', '(', ')', '[', ']', '/', '\\', '|', '-', '—', '·'],
                StringSplitOptions.RemoveEmptyEntries)
            .Select(token => token.Trim('.', '"', '\'', '*', '#').ToLowerInvariant())
            .Where(token => token.Length > 0);
}
