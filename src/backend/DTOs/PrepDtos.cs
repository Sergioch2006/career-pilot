namespace CareerPilot.Api.DTOs;

public record CreatePrepQuestionRequest(
    string Question,
    string? Topic = null,
    string? Language = null
);

public record UpdatePrepQuestionRequest(string Status);

public record CreatePrepAttemptRequest(string Answer);

public record PrepAttemptResponse(
    int Id,
    string Answer,
    DateTime SubmittedAt,
    string? EvaluationJson,
    DateTime? EvaluatedAt,
    string? EvaluationProvider,
    string? EvaluationModel
);

public record PrepQuestionResponse(
    int Id,
    string Question,
    string? Topic,
    string Source,
    int? JobOfferId,
    string? JobTitle,
    string? GapTopic,
    string Language,
    string Status,
    DateTime CreatedAt,
    IReadOnlyList<PrepAttemptResponse> Attempts
);

public record ImportProfileQaResponse(int Imported, int Skipped);

public record CreatePrepPromotionRequest(
    string ProposedText,
    bool AlsoSaveAsMilestone = false,
    string? MilestoneTitle = null,
    string? MilestoneTags = null
);

public record PrepPromotionResponse(
    int Id,
    int PrepAttemptId,
    string Question,
    string ProposedText,
    string Target,
    string Status,
    DateTime CreatedAt,
    DateTime? DecidedAt,
    int? AppliedProfileQaId,
    bool AlsoSaveAsMilestone = false,
    string? MilestoneTitle = null,
    string? MilestoneTags = null,
    int? AppliedMilestoneId = null
);

