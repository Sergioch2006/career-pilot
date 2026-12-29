namespace CareerPilot.Api.Models;

/// <summary>
/// Aprendizado/marco técnico cadastrado pelo candidato para injeção opcional em currículos ATS. Sem seed: a lista nasce vazia e só contém o que ele cadastrar.
/// </summary>
public class ProjectMilestone
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = "Engenharia";
    public string? Tags { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
