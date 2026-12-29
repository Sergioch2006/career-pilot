using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using CareerPilot.Api.Models;

namespace CareerPilot.Api.Options;

/// <summary>
/// Orçamento de tamanho do recorte ATS (Fase 7.1). O inventário (perfil)
/// cresce sem limite; o currículo enviado, não. Configurável na seção
/// "AtsBudget" do appsettings; entra no fingerprint do cache.
/// </summary>
public class AtsBudgetOptions
{
    public const string SectionName = "AtsBudget";

    public int MaxSkills { get; set; } = 32;
    public int MaxBulletsRelevantExperience { get; set; } = 6;
    public int MaxBulletsOtherExperience { get; set; } = 3;
    /// <summary>Quantas primeiras experiências (já ordenadas por relevância
    /// pelo modelo) recebem o orçamento maior de bullets.</summary>
    public int RelevantExperienceCount { get; set; } = 4;
    public int MaxProjects { get; set; } = 3;
    public int MaxProfileQa { get; set; } = 16;

    public string FingerprintMaterial() =>
        $"{MaxSkills}|{MaxBulletsRelevantExperience}|{MaxBulletsOtherExperience}|" +
        $"{RelevantExperienceCount}|{MaxProjects}|{MaxProfileQa}";
}

