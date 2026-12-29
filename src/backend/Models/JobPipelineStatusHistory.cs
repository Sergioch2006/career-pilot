namespace CareerPilot.Api.Models;

/// <summary>
/// Histórico de transições do funil de candidatura de uma vaga
/// (PipelineStatus), separado do status técnico da análise.
/// </summary>
public class JobPipelineStatusHistory
{
    public int Id { get; set; }
    public int JobOfferId { get; set; }
    public string? FromStatus { get; set; }
    public string ToStatus { get; set; } = string.Empty;
    public string? Note { get; set; }
    public DateTime ChangedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Valores válidos do funil de candidatura.</summary>
public static class PipelineStatuses
{
    public const string Nova = "Nova";
    public const string Avaliando = "Avaliando";
    public const string ProntaParaCandidatura = "ProntaParaCandidatura";
    public const string Candidatado = "Candidatado";
    public const string EmProcesso = "EmProcesso";
    public const string Oferta = "Oferta";
    public const string Rejeitada = "Rejeitada";
    public const string Descartada = "Descartada";

    public static readonly IReadOnlyList<string> All =
    [
        Nova, Avaliando, ProntaParaCandidatura, Candidatado,
        EmProcesso, Oferta, Rejeitada, Descartada
    ];

    public static bool IsValid(string? status) =>
        status is not null && All.Contains(status);
}
