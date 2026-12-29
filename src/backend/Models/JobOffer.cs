namespace CareerPilot.Api.Models;

/// <summary>
/// Armazena vagas ofertadas e o resultado da análise de aderência.
/// </summary>
public class JobOffer
{
    public int Id { get; set; }
    public int? UserProfileId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Company { get; set; } = string.Empty;
    public string? Url { get; set; }
    public string Description { get; set; } = string.Empty;

    public string? RequirementsJson { get; set; }

    /// <summary>
    /// Cache do currículo ATS gerado (payload JSON do LLM). Preview, PDF e
    /// DOCX reaproveitam sem nova chamada enquanto o fingerprint das
    /// entradas (vaga, perfil, ProfileQA, milestones) não mudar.
    /// </summary>
    public string? AtsResumeJson { get; set; }
    public string? AtsResumeFingerprint { get; set; }
    public DateTime? AtsResumeGeneratedAt { get; set; }
    public decimal? FitScore { get; set; }
    public string? FitAnalysisJson { get; set; }

    /// <summary>
    /// Status da análise: "UpToDate", "Reanalyzing" ou "Error".
    /// </summary>
    public string AnalysisStatus { get; set; } = "UpToDate";

    /// <summary>Chave externa estável da vaga (deduplicação/idempotência).</summary>
    public string? ExternalId { get; set; }

    // Origem da vaga (de onde ela veio, distinto do link de destino).
    public string? SourceMailbox { get; set; }
    public string? SourcePlatform { get; set; }
    public DateTime? SourceMessageDate { get; set; }
    public string? SourceSubject { get; set; }

    /// <summary>
    /// Status no funil de candidatura (ver PipelineStatuses), separado do
    /// AnalysisStatus técnico. Transições ficam em JobPipelineStatusHistory.
    /// </summary>
    public string PipelineStatus { get; set; } = PipelineStatuses.Nova;

    // Campos estruturados de triagem.
    public string? WorkModel { get; set; }
    public string? SeniorityLevel { get; set; }
    public string? ContractType { get; set; }
    public string? JobLanguage { get; set; }
    public string? TriageVerdict { get; set; }
    public string? TriageReason { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
