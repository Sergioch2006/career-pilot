namespace CareerPilot.Api.Options;

/// <summary>
/// Orquestração sequencial de GPU (GPU local): Kev (~12 GB) e Magnitude
/// (Muse Glimmer 30B) nunca ficam residentes juntos. Quem precisa da GPU
/// pede ao orquestrador; ele para o outro somente se foi ele quem subiu
/// (nunca mata processo do usuário), espera a VRAM liberar e sobe o alvo.
/// Se o outro estiver ativo e não for nosso, não contende: Kev cai para
/// fallback advisory; tarefa local do Magnitude segue retry/backoff e,
/// persistindo, o fallback pago DeepSeek -> Qwen -> Google assume
/// (Magnitude continua no roteamento, fora da cadeia de fallback pago).
/// </summary>
public class GpuOptions
{
    public const string SectionName = "Gpu";

    /// <summary>CLI do Magnitude; %LOCALAPPDATA% é expandido.</summary>
    public string MagnitudeCliPath { get; set; } =
        @"%LOCALAPPDATA%\Programs\Magnitude CLI\magnitude.exe";

    public int MagnitudePort { get; set; } = 10100;

    /// <summary>Sobe o Magnitude sob demanda nas tarefas locais de prep
    /// (PrepEvaluation/ProfileInterviewer). O scan 09:00/15:00 não usa
    /// Magnitude: JobFit é DeepSeek e ATS/MarketResearch são Qwen.</summary>
    public bool MagnitudeAutoStart { get; set; } = true;

    /// <summary>Para o Magnitude (se fomos nós que subimos) após esse tempo
    /// sem uso. &lt;= 0 desliga o idle-stop.</summary>
    public int MagnitudeIdleStopMinutes { get; set; } = 15;

    public int MagnitudeStartupTimeoutSeconds { get; set; } = 180;

    /// <summary>Id canônico (`magnitude models list`) cuja carga é pedida
    /// ao preparar o Magnitude. A carga é assíncrona e lenta (medido
    /// 2026-12-28: minutos, VRAM oscilando); pedir cedo evita a primeira
    /// tarefa de prep pagar a carga inteira. Vazio desliga o pedido.</summary>
    public string? MagnitudeModelId { get; set; } =
        "hf:magnitudedev/Muse-Glimmer-1.5-30B-GGUF/IQ2_XXS/Muse-Glimmer-1.5-30B-IQ2_XXS.gguf";

    /// <summary>VRAM usada acima disso (sem o alvo escutando) = GPU ocupada
    /// por outro processo: não sobe nada, cai para fallback.</summary>
    public long VramBusyThresholdMiB { get; set; } = 4096;

    /// <summary>Intervalo de polling de health/porta (testes reduzem).</summary>
    public int PollIntervalMs { get; set; } = 2000;
}
