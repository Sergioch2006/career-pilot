namespace CareerPilot.Api.Options;

/// <summary>
/// Perfil de execução: "Local" (ambiente local; Magnitude, Brave/Playwright MCP
/// via stdio disponíveis) ou "Cloud" (sem provedor local nem servidores MCP
/// stdio; só serviços remotos). Trocar de ambiente = trocar esta configuração.
/// </summary>
public class RuntimeOptions
{
    public const string SectionName = "Runtime";

    public string Profile { get; set; } = "Local";

    public bool IsCloud => Profile.Equals("Cloud", StringComparison.OrdinalIgnoreCase);
    public bool IsLocal => !IsCloud;
}
