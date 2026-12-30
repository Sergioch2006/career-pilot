namespace CareerPilot.Api.DTOs;

/// <summary>
/// Carta de apresentação gerada para uma vaga (spec 002). O texto já
/// passou pelas guardas determinísticas, é editável no frontend e fica
/// persistido em FitAnalysisJson.carta_apresentacao para reuso sem nova
/// chamada de IA. Nada é enviado para fora.
/// </summary>
public record CoverLetterResponse(
    int JobId,
    string Language,
    string CoverLetter,
    IReadOnlyList<string> RemovedUnevidencedTerms,
    DateTime GeneratedAt
);
