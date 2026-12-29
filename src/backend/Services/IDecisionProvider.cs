namespace CareerPilot.Api.Services;

/// <summary>
/// Tipos de pergunta do contrato System One (TypeSafe/Kev):
/// Noul = sim/não com probabilidade; Choice = uma opção entre várias;
/// Score = nível ordenado (média ponderada dos níveis).
/// </summary>
public enum DecisionQuestionType
{
    Noul,
    Choice,
    Score
}

/// <summary>
/// Pergunta tipada de decisão. Para Choice, <paramref name="Options"/> mapeia
/// nome da opção -> descrição (ou null). Para Score,
/// <paramref name="Criteria"/> lista os níveis do menor para o maior.
/// Noul não usa nenhum dos dois.
/// </summary>
public record DecisionQuestion(
    string Id,
    DecisionQuestionType Type,
    string Instructions,
    IReadOnlyList<string>? Criteria = null,
    IReadOnlyDictionary<string, string?>? Options = null);

/// <summary>
/// Resposta de uma pergunta. Noul preenche Probability (P(sim)) e
/// Probabilities {"true"/"false"}; Choice preenche Choice, Probabilities por
/// opção e Confidence; Score preenche Score (média do nível, base 0),
/// Probabilities por índice do nível ("0".."n") e Confidence.
/// </summary>
public record DecisionAnswer(
    string Id,
    DecisionQuestionType Type,
    double? Probability,
    string? Choice,
    double? Score,
    IReadOnlyDictionary<string, double> Probabilities,
    double? Confidence);

/// <summary>
/// Resultado de uma chamada ao provedor. Available=false significa
/// indisponível (desligado, Kev parado, timeout, HTTP, resposta inválida):
/// quem chama segue pelo fallback determinístico/LLM — nunca é erro fatal.
/// </summary>
public record DecisionResult(
    bool Available,
    string Provider,
    string? UnavailableReason,
    IReadOnlyDictionary<string, DecisionAnswer> Answers,
    double LatencyMs)
{
    public static DecisionResult Unavailable(string provider, string reason, double latencyMs = 0) =>
        new(false, provider, reason, new Dictionary<string, DecisionAnswer>(), latencyMs);
}

/// <summary>
/// Provedor local de decisão consultiva. Implementações nunca lançam para o
/// chamador (exceto cancelamento pedido pelo próprio chamador): falha vira
/// <see cref="DecisionResult"/> indisponível com o motivo.
/// </summary>
public interface IDecisionProvider
{
    string ProviderName { get; }

    Task<DecisionResult> DecideAsync(
        string state,
        IReadOnlyList<DecisionQuestion> questions,
        CancellationToken cancellationToken = default);
}
