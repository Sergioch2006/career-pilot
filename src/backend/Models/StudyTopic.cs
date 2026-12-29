namespace CareerPilot.Api.Models;

/// <summary>
/// Tópico do Plano de Estudos dentro da Preparação (aprovado 2026-12-29).
/// Organiza gaps/tecnologias com links de estudo e status manual do usuário.
/// Isolado como o resto da Preparação: nada aqui escreve em perfil,
/// ProfileQA, match ou ATS; conhecimento só entra no perfil pela promoção
/// explícita existente (PrepPromotion).
/// </summary>
public class StudyTopic
{
    public int Id { get; set; }
    /// <summary>Slug estável do seed (chave de idempotência).</summary>
    public string Slug { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    /// <summary>Descrição do gap (o que falta e por que importa).</summary>
    public string GapDescription { get; set; } = string.Empty;
    /// <summary>
    /// Valor de PrepQuestion.Topic que liga perguntas da Preparação a este
    /// tópico (ex.: "kubernetes"). Nulo = sem perguntas vinculadas.
    /// </summary>
    public string? PrepTopic { get; set; }
    /// <summary>NaoIniciado | Estudando | Atestado (editável pelo usuário).</summary>
    public string Status { get; set; } = StudyTopicStatuses.NaoIniciado;
    public int SortOrder { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public List<StudyResource> Resources { get; set; } = [];
}

/// <summary>Link de estudo de um tópico (vídeo, curso, roteiro).</summary>
public class StudyResource
{
    public int Id { get; set; }
    public int StudyTopicId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public int SortOrder { get; set; }

    public StudyTopic? StudyTopic { get; set; }
}

public static class StudyTopicStatuses
{
    public const string NaoIniciado = "NaoIniciado";
    public const string Estudando = "Estudando";
    public const string Atestado = "Atestado";

    public static readonly string[] All = [NaoIniciado, Estudando, Atestado];
}
