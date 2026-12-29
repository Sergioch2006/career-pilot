namespace CareerPilot.Api.Options;

/// <summary>
/// Provedor local de decisÃ£o (Kev, System One) â€” apenas consultivo
/// (advisory): nunca bloqueia, rejeita ou exclui nada sozinho. Se o Kev
/// estiver parado/indisponÃ­vel, o fluxo degrada em silÃªncio para o
/// comportamento determinÃ­stico/LLM atual (fallback). Defaults seguros no
/// cÃ³digo; a seÃ§Ã£o "Decision" do appsettings pode sobrescrever sem tocar
/// em arquivos de chave. DeepSeek/Qwen nÃ£o sÃ£o afetados.
///
/// Chaves: Enabled (liga/desliga), BaseUrl, Model, TimeoutSeconds,
/// UncertaintyLow/High (faixa de incerteza da triagem de elegibilidade),
/// MaxEvidenceTerms, MaxStateChars.
/// </summary>
public class DecisionOptions
{
    public const string SectionName = "Decision";

    /// <summary>Ligado por padrÃ£o porque Ã© sÃ³ advisory e degrada sem o Kev.</summary>
    public bool Enabled { get; set; } = true;

    public string BaseUrl { get; set; } = "http://127.0.0.1:8009";

    public string Model { get; set; } = "kev-latest";

    /// <summary>Timeout da chamada de decisÃ£o. Medido 2026-12-28: estado de
    /// ~75 tokens responde em ~1,7 s; 511 tokens levam ~9 s e 1.460 tokens
    /// ~29 s (sem kernels otimizados). Por isso o estado Ã© um excerto
    /// focado (MaxStateChars) e o timeout padrÃ£o Ã© folgado: timeout curto
    /// abandona o cliente mas o Kev continua processando e enfileira o
    /// prÃ³ximo pedido.</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Faixa de incerteza [Low, High]: dentro dela, triagem de
    /// elegibilidade nÃ£o decide sozinha â€” vai para fallback (LLM/humano).
    /// Eval 2026-12-28: sÃ³ 3/53 binÃ¡rias caÃ­ram nessa faixa.</summary>
    public double UncertaintyLow { get; set; } = 0.35;
    public double UncertaintyHigh { get; set; } = 0.65;

    /// <summary>Teto de termos por prÃ©-checagem de evidÃªncia (uma chamada
    /// em lote ao Kev; latÃªncia ~1,6 s/caso no eval).</summary>
    public int MaxEvidenceTerms { get; set; } = 12;

    /// <summary>Teto do excerto do inventÃ¡rio enviado ao Kev. O inventÃ¡rio
    /// inteiro Ã© lento demais (latÃªncia ~20 ms/token medido); o serviÃ§o de
    /// evidÃªncia monta um excerto com os parÃ¡grafos mais relevantes aos
    /// termos atÃ© esse teto.</summary>
    public int MaxStateChars { get; set; } = 2000;

    /// <summary>Sobe o Kev sob demanda quando um lote de decisÃ£o chega
    /// (scan 09:00/15:00, preview ATS, endpoint) e para por idle. Ã‰ o
    /// ciclo pedido: Kev sÃ³ residente durante a execuÃ§Ã£o que precisa dele.
    /// Desligado: sÃ³ usa um Kev jÃ¡ rodando (subido manualmente).</summary>
    public bool AutoStart { get; set; } = true;

    /// <summary>Para o Kev (se fomos nÃ³s que subimos) apÃ³s esse tempo sem
    /// uso, liberando a VRAM para o Magnitude. &lt;= 0 desliga.</summary>
    public int IdleStopMinutes { get; set; } = 10;

    public string StartScriptPath { get; set; } =
        ""; // configure Decision:StartScriptPath locally

    /// <summary>Espera mÃ¡xima pela porta do Kev apÃ³s subir. Medido
    /// 2026-12-28: ~4,5 min do start atÃ© escutar (carga dos pesos).</summary>
    public int StartupTimeoutSeconds { get; set; } = 360;
}


