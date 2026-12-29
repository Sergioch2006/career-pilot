namespace CareerPilot.Api.Models;

/// <summary>
/// Pergunta do módulo de preparação para entrevista (Fase 6). Isolada do
/// fluxo principal: responder/avaliar aqui nunca altera perfil, ProfileQA,
/// match ou ATS. JobOfferId é só origem histórica (SetNull ao apagar a vaga).
/// </summary>
public class PrepQuestion
{
    public int Id { get; set; }
    public string Question { get; set; } = string.Empty;
    public string? Topic { get; set; }
    /// <summary>job-gap | manual | profile-qa-import</summary>
    public string Source { get; set; } = "manual";
    public int? JobOfferId { get; set; }
    public string? GapTopic { get; set; }
    public string Language { get; set; } = "pt-BR";
    /// <summary>Pendente | Respondida | Arquivada</summary>
    public string Status { get; set; } = "Pendente";
    /// <summary>Id da ProfileQA de origem quando importada (dedupe da importação).</summary>
    public int? SourceProfileQaId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public JobOffer? JobOffer { get; set; }
    public List<PrepAttempt> Attempts { get; set; } = [];
}

/// <summary>Tentativa de resposta, imutável: responder de novo cria outra.</summary>
public class PrepAttempt
{
    public int Id { get; set; }
    public int PrepQuestionId { get; set; }
    public string Answer { get; set; } = string.Empty;
    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;
    /// <summary>JSON da rubrica de avaliação (Fase 6.2); nulo até avaliar.</summary>
    public string? EvaluationJson { get; set; }
    public DateTime? EvaluatedAt { get; set; }
    public string? EvaluationProvider { get; set; }
    public string? EvaluationModel { get; set; }

    public PrepQuestion? PrepQuestion { get; set; }
}

/// <summary>
/// Proposta de promoção de um fato da preparação para o perfil (Fase 6.3).
/// É a única ponte de escrita do módulo para fora, e só a aprovação explícita
/// de o usuário escreve: cria uma ProfileQA respondida nova no perfil ativo.
/// </summary>
public class PrepPromotion
{
    public int Id { get; set; }
    public int PrepAttemptId { get; set; }
    /// <summary>Texto final proposto, editável antes de propor.</summary>
    public string ProposedText { get; set; } = string.Empty;
    /// <summary>ProfileQA (único destino no MVP)</summary>
    public string Target { get; set; } = "ProfileQA";
    /// <summary>Proposta | Aprovada | Recusada</summary>
    public string Status { get; set; } = "Proposta";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? DecidedAt { get; set; }
    /// <summary>ProfileQA criada na aprovação (auditoria).</summary>
    public int? AppliedProfileQaId { get; set; }
    /// <summary>Na aprovação, salvar também como aprendizado (ProjectMilestone).</summary>
    public bool AlsoSaveAsMilestone { get; set; }
    /// <summary>Título/tags do aprendizado, editáveis na proposta; nulos = derivar do gap/tópico.</summary>
    public string? MilestoneTitle { get; set; }
    public string? MilestoneTags { get; set; }
    /// <summary>Aprendizado criado na aprovação (auditoria).</summary>
    public int? AppliedMilestoneId { get; set; }

    public PrepAttempt? PrepAttempt { get; set; }
}

