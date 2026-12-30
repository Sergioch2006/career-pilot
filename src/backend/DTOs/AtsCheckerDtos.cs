namespace CareerPilot.Api.DTOs;

/// <summary>
/// Relatório da auditoria determinística de PDF externo (spec 001).
/// Códigos de check neutros de idioma: quem traduz (PT-br/EN-us) é o
/// frontend via react-i18next. Nenhum dado do PDF é persistido.
/// </summary>
public record AtsCheckerReport(
    int Score,
    int PageCount,
    int WordCount,
    long FileSizeBytes,
    int? JobId,
    AtsCheckerKeywordSummary? Keywords,
    IReadOnlyList<AtsCheckerCheck> Checks,
    DateTime GeneratedAt
);

/// <summary>Resumo do check de keywords contra a vaga (null sem jobId).</summary>
public record AtsCheckerKeywordSummary(
    int Total,
    int Present,
    IReadOnlyList<string> Missing
);

/// <summary>
/// Um check da auditoria: status pass/warn/fail, se é heurística de
/// layout (rotulada honestamente), evidência contável e itens com teto.
/// Items nunca traz valor de dado pessoal — só categorias/termos.
/// </summary>
public record AtsCheckerCheck(
    string Code,
    string Status,
    bool Heuristic,
    IReadOnlyDictionary<string, long> Evidence,
    IReadOnlyList<string> Items
);
