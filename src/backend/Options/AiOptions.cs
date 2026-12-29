namespace CareerPilot.Api.Options;

public enum AiTaskType
{
    ProfileIngestion,
    JobFitAndCascade,
    ProfileInterviewer,
    EvalGates,
    MarketResearch,
    AtsResumeGenerator,
    InterviewGuide,
    PrepEvaluation,
    Fallback
}

public class AiOptions
{
    public const string SectionName = "AI";

    // Campos legados mantidos para compatibilidade retroativa
    public string Provider { get; set; } = "Ollama";
    public string? ApiKey { get; set; }
    public string Model { get; set; } = "llama3.2";
    public string? Endpoint { get; set; }
    public AiFallbackOptions? Fallback { get; set; }

    public Dictionary<string, AiProviderConfig> Providers { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public AiTaskRoutingOptions TaskRouting { get; set; } = new();
}

public class AiProviderConfig
{
    public string Type { get; set; } = string.Empty; // Google, OpenAI, OpenAICompatible, Ollama
    public string? ApiKey { get; set; }
    public string Model { get; set; } = string.Empty;
    public string? Endpoint { get; set; }
    public decimal InputCostPerMillion { get; set; }
    public decimal OutputCostPerMillion { get; set; }
    // DashScope/Qwen: enable_thinking no corpo da requisicao. Null = nao enviar
    // (padrao do modelo); false desliga o raciocinio (ATS qwen4-35b-a3b).
    public bool? EnableThinking { get; set; }
    // Google/Gemini: thinkingConfig.thinkingLevel (minimal/low/medium/high).
    // Null = nao enviar (padrao do modelo); "minimal" no Helium fallback do ATS.
    public string? ThinkingLevel { get; set; }
}

public class AiTaskRoutingOptions
{
    public string ProfileIngestion { get; set; } = "DeepSeek";
    public string JobFitAndCascade { get; set; } = "DeepSeek";
    public string ProfileInterviewer { get; set; } = "Magnitude";
    public string EvalGates { get; set; } = "Magnitude";
    public string MarketResearch { get; set; } = "Qwen";
    public string AtsResumeGenerator { get; set; } = "QwenAts";
    // Fallback especifico do ATS: Helium minimal primeiro (diversidade de
    // fornecedor; decisao usuário 28/12/2026 apos eval), depois qwen-plus.
    public List<string> AtsFallbackChain { get; set; } = ["GoogleHelium", "Qwen", "DeepSeek"];
    public string InterviewGuide { get; set; } = "Google";
    public string PrepEvaluation { get; set; } = "Magnitude";
    public string Fallback { get; set; } = "DeepSeek";
    public List<string> FallbackChain { get; set; } = ["DeepSeek", "Qwen", "Google"];
}

public class AiFallbackOptions
{
    public string Provider { get; set; } = string.Empty;
    public string? ApiKey { get; set; }
    public string Model { get; set; } = string.Empty;
    public string? Endpoint { get; set; }
}
