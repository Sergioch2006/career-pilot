using System.Text.RegularExpressions;

namespace CareerPilot.Api.Services;

public enum DecisionVerdict
{
    /// <summary>Decisão local aceita (consultiva).</summary>
    Accepted,

    /// <summary>Não decidir localmente: fallback para LLM/humano.</summary>
    NeedsFallback,

    /// <summary>Provedor indisponível: fallback, sem decisão local.</summary>
    Unavailable
}

public record PolicyDecision(
    DecisionVerdict Verdict,
    bool? Value,
    double? Probability,
    string Reason);

/// <summary>
/// Política pura de limiar + fallback sobre as probabilidades do provedor
/// local (eval Kev-4B 2026-12-28, aprovado apos eval):
/// - Evidência no inventário: aceita direto (100% no eval, sem incerteza);
///   a cobertura determinística de termos exatos continua a garantia final.
/// - Elegibilidade: triagem só fora da faixa de incerteza [low, high];
///   dentro dela, fallback. Nunca exclui por liderança quando o texto cita
///   mentoria (erro conhecido do Kev: mentoria técnica lida como liderança).
/// - Relevância: só ranking relativo, sem limiar absoluto (o Kev comprime
///   o topo da escala).
/// Nada aqui bloqueia/rejeita/exclui: é advisory para o fluxo chamador.
/// </summary>
public static partial class DecisionPolicy
{
    public const string ReasonEvidenceDirect = "evidence_direct";
    public const string ReasonOutsideUncertaintyBand = "outside_uncertainty_band";
    public const string ReasonUncertainBand = "uncertain_band";
    public const string ReasonMentoringGuard = "mentoring_guard";
    public const string ReasonMissingAnswer = "missing_answer";

    // mentor, mentoria, mentorar, mentoring, mentorship... (prefixo mentor*)
    [GeneratedRegex(@"\bmentor\w*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MentoringRegex();

    public static bool ContainsMentoring(string? text) =>
        !string.IsNullOrEmpty(text) && MentoringRegex().IsMatch(text);

    /// <summary>Evidência: aceita direto a probabilidade (sim se >= 0,5).</summary>
    public static PolicyDecision EvaluateEvidence(DecisionResult result, string questionId)
    {
        if (!result.Available)
        {
            return new PolicyDecision(
                DecisionVerdict.Unavailable, null, null,
                result.UnavailableReason ?? "unavailable");
        }

        if (!result.Answers.TryGetValue(questionId, out var answer) ||
            answer.Probability is not { } probability)
        {
            return new PolicyDecision(DecisionVerdict.NeedsFallback, null, null, ReasonMissingAnswer);
        }

        return new PolicyDecision(
            DecisionVerdict.Accepted, probability >= 0.5, probability, ReasonEvidenceDirect);
    }

    /// <summary>
    /// Triagem de elegibilidade: decide só fora de [low, high]. Para a
    /// pergunta de liderança, menção a mentoria força fallback sempre —
    /// exclusão por liderança nunca sai do provedor local nesse caso.
    /// </summary>
    public static PolicyDecision EvaluateEligibility(
        DecisionResult result,
        string questionId,
        string? postingText,
        bool isLeadershipQuestion,
        double uncertaintyLow,
        double uncertaintyHigh)
    {
        if (!result.Available)
        {
            return new PolicyDecision(
                DecisionVerdict.Unavailable, null, null,
                result.UnavailableReason ?? "unavailable");
        }

        if (!result.Answers.TryGetValue(questionId, out var answer) ||
            answer.Probability is not { } probability)
        {
            return new PolicyDecision(DecisionVerdict.NeedsFallback, null, null, ReasonMissingAnswer);
        }

        if (isLeadershipQuestion && ContainsMentoring(postingText))
        {
            return new PolicyDecision(
                DecisionVerdict.NeedsFallback, null, probability, ReasonMentoringGuard);
        }

        if (probability >= uncertaintyLow && probability <= uncertaintyHigh)
        {
            return new PolicyDecision(
                DecisionVerdict.NeedsFallback, null, probability, ReasonUncertainBand);
        }

        return new PolicyDecision(
            DecisionVerdict.Accepted, probability > uncertaintyHigh, probability,
            ReasonOutsideUncertaintyBand);
    }

    /// <summary>
    /// Relevância como ranking relativo: ordena do maior score para o menor,
    /// sem cortar por limiar absoluto; itens sem score vão para o fim,
    /// mantendo a ordem original entre empates (ordenação estável).
    /// </summary>
    public static IReadOnlyList<T> RankByRelevance<T>(
        IEnumerable<T> items,
        Func<T, double?> score)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(score);

        return items
            .Select((item, index) => (item, index, value: score(item)))
            .OrderByDescending(x => x.value.HasValue)
            .ThenByDescending(x => x.value ?? double.NegativeInfinity)
            .ThenBy(x => x.index)
            .Select(x => x.item)
            .ToList();
    }
}
