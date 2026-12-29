using System.Text.Json;

namespace CareerPilot.Api.DTOs;

public record AnalyzeJobOfferRequest(
    string? Title,
    string? Company,
    string? Url,
    string? Description,
    int? ProfileId = null,
    string? ExternalId = null,
    string? SourceMailbox = null,
    string? SourcePlatform = null,
    DateTime? SourceMessageDate = null,
    string? SourceSubject = null,
    string? WorkModel = null,
    string? SeniorityLevel = null,
    string? ContractType = null,
    string? JobLanguage = null,
    string? TriageVerdict = null,
    string? TriageReason = null
);

public record UpdatePipelineStatusRequest(
    string Status,
    string? Note = null
);

public record JobPipelineStatusHistoryResponse(
    int Id,
    int JobOfferId,
    string? FromStatus,
    string ToStatus,
    string? Note,
    DateTime ChangedAt
);

public record GenerateAtsResumeRequest(
    IReadOnlyList<int>? MilestoneIds = null,
    string Format = "preview",
    bool ForceRegenerate = false
);

public record JobOfferAnalysisResponse(
    int Id,
    string Title,
    string Company,
    string? Url,
    string Description,
    decimal? FitScore,
    string AnalysisStatus,
    int? UserProfileId,
    JsonElement? Requirements,
    JsonElement? FitAnalysis,
    DateTime CreatedAt,
    string? UserProfileName = null,
    string? ExternalId = null,
    string? SourceMailbox = null,
    string? SourcePlatform = null,
    DateTime? SourceMessageDate = null,
    string? SourceSubject = null,
    string PipelineStatus = "Nova",
    string? WorkModel = null,
    string? SeniorityLevel = null,
    string? ContractType = null,
    string? JobLanguage = null,
    string? TriageVerdict = null,
    string? TriageReason = null
);
