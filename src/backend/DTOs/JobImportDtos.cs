namespace CareerPilot.Api.DTOs;

/// <summary>
/// Item de importação em lote (integração Muse → CareerPilot). A descrição
/// completa é obrigatória: quem importa já abriu a vaga e verificou o
/// anúncio; o CareerPilot não rebusca a página.
/// </summary>
public record ImportJobItem(
    string? ExternalId,
    string? Title,
    string? Company,
    string? Url,
    string? Description,
    string? SourceMailbox = null,
    string? SourcePlatform = null,
    DateTime? SourceMessageDate = null,
    string? SourceSubject = null,
    string? WorkModel = null,
    string? SeniorityLevel = null,
    string? ContractType = null,
    string? JobLanguage = null,
    string? TriageVerdict = null,
    string? TriageReason = null,
    bool? Analyze = null
);

public record ImportJobsRequest(
    IReadOnlyList<ImportJobItem> Items,
    bool AnalyzeApproved = false,
    bool GenerateAts = false,
    int Version = 1
);

/// <summary>Status por item: created | duplicate | quarantined | analyzed | error.</summary>
public record ImportJobResult(
    string? ExternalId,
    string Status,
    int? JobId,
    string? Error,
    decimal? FitScore = null,
    string? AtsPath = null
);

public record ImportJobsResponse(
    int Version,
    IReadOnlyList<ImportJobResult> Results
);
