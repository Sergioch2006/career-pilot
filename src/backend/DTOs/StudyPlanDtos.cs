namespace CareerPilot.Api.DTOs;

public record UpdateStudyTopicStatusRequest(string Status);

public record StudyResourceResponse(
    int Id,
    string Title,
    string Url,
    int SortOrder
);

/// <summary>
/// Tópico do Plano de Estudos com progresso das perguntas vinculadas da
/// Preparação (match por PrepQuestion.Topic = PrepTopic, sem arquivadas).
/// ProgressPercent = respondidas / total (0 quando não ha perguntas).
/// </summary>
public record StudyTopicResponse(
    int Id,
    string Slug,
    string Title,
    string GapDescription,
    string? PrepTopic,
    string Status,
    int SortOrder,
    IReadOnlyList<StudyResourceResponse> Resources,
    int QuestionsTotal,
    int QuestionsAnswered,
    int QuestionsEvaluated,
    int ProgressPercent
);
