using CareerPilot.Api.Data;
using CareerPilot.Api.Options;
using CareerPilot.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace CareerPilot.Api.Controllers;

/// <summary>
/// Decisão local consultiva (Kev). Advisory apenas: nada aqui bloqueia,
/// rejeita ou exclui — sem Kev, a resposta diz indisponível e o fluxo
/// determinístico/LLM segue como antes.
/// </summary>
[ApiController]
[Route("api/decisions")]
public class DecisionsController : ControllerBase
{
    private readonly IEvidenceAdvisoryService _evidenceAdvisory;
    private readonly CareerPilotDbContext _dbContext;
    private readonly DecisionOptions _options;
    private readonly GpuOptions _gpuOptions;
    private readonly IGpuOrchestrator _gpu;

    public DecisionsController(
        IEvidenceAdvisoryService evidenceAdvisory,
        CareerPilotDbContext dbContext,
        IOptions<DecisionOptions> options,
        IOptions<GpuOptions> gpuOptions,
        IGpuOrchestrator gpu)
    {
        _evidenceAdvisory = evidenceAdvisory;
        _dbContext = dbContext;
        _options = options.Value;
        _gpuOptions = gpuOptions.Value;
        _gpu = gpu;
    }

    public record EvidenceRequest(string? InventoryText, IReadOnlyList<string>? Terms);

    /// <summary>Configuração efetiva (sem segredos: só switches locais).</summary>
    [HttpGet("status")]
    public IActionResult Status() => Ok(new
    {
        provider = KevDecisionProvider.Name,
        enabled = _options.Enabled,
        baseUrl = _options.BaseUrl,
        model = _options.Model,
        timeoutSeconds = _options.TimeoutSeconds,
        uncertaintyLow = _options.UncertaintyLow,
        uncertaintyHigh = _options.UncertaintyHigh,
        autoStart = _options.AutoStart,
        idleStopMinutes = _options.IdleStopMinutes,
        startScriptPath = _options.StartScriptPath,
        magnitudeAutoStart = _gpuOptions.MagnitudeAutoStart,
        magnitudeIdleStopMinutes = _gpuOptions.MagnitudeIdleStopMinutes,
        advisoryOnly = true,
        gpu = GpuStatusPayload()
    });

    public record GpuTargetRequest(string? Target);

    /// <summary>
    /// Janela sequencial de GPU: prepara Kev ou Magnitude (para o outro se
    /// fomos nós que subimos; nunca mata processo manual). Usado pelo scan
    /// 09:00/15:00 e para verificação manual do ciclo.
    /// </summary>
    [HttpPost("gpu/prepare")]
    public async Task<IActionResult> GpuPrepare(
        [FromBody] GpuTargetRequest? request, CancellationToken cancellationToken)
    {
        var target = request?.Target?.Trim().ToLowerInvariant();
        var result = target switch
        {
            "kev" => await _gpu.EnsureKevAsync(cancellationToken),
            "magnitude" => await _gpu.EnsureMagnitudeAsync(cancellationToken),
            _ => null
        };
        if (result is null)
        {
            return BadRequest(new { error = "target deve ser 'kev' ou 'magnitude'." });
        }

        return Ok(new { target, ready = result.Ready, reason = result.Reason, gpu = GpuStatusPayload() });
    }

    /// <summary>Para Kev/Magnitude somente se fomos nós que subimos.</summary>
    [HttpPost("gpu/stop")]
    public async Task<IActionResult> GpuStop(
        [FromBody] GpuTargetRequest? request, CancellationToken cancellationToken)
    {
        var target = request?.Target?.Trim().ToLowerInvariant();
        bool? stopped = target switch
        {
            "kev" => await _gpu.StopKevAsync(force: true, cancellationToken),
            "magnitude" => await _gpu.StopMagnitudeAsync(force: true, cancellationToken),
            _ => null
        };
        if (stopped is null)
        {
            return BadRequest(new { error = "target deve ser 'kev' ou 'magnitude'." });
        }

        return Ok(new { target, stopped, gpu = GpuStatusPayload() });
    }

    private object GpuStatusPayload()
    {
        var status = _gpu.GetStatus();
        return new
        {
            kevListening = status.KevListening,
            kevStartedByUs = status.KevStartedByUs,
            kevInFlight = status.KevInFlight,
            kevLastUseUtc = status.KevLastUseUtc,
            magnitudeListening = status.MagnitudeListening,
            magnitudeStartedByUs = status.MagnitudeStartedByUs,
            magnitudeInFlight = status.MagnitudeInFlight,
            magnitudeLastUseUtc = status.MagnitudeLastUseUtc,
            vramUsedMiB = status.VramUsedMiB
        };
    }

    /// <summary>
    /// Pré-checagem de evidência: os termos têm evidência no inventário?
    /// Sem inventoryText, usa o inventário do perfil ativo.
    /// </summary>
    [HttpPost("evidence")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Evidence(
        [FromBody] EvidenceRequest? request,
        CancellationToken cancellationToken)
    {
        var terms = request?.Terms?
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .ToList() ?? [];
        if (terms.Count == 0)
        {
            return BadRequest(new { error = "Informe ao menos um termo em 'terms'." });
        }

        var inventoryText = request?.InventoryText;
        int? profileId = null;
        if (string.IsNullOrWhiteSpace(inventoryText))
        {
            var profile = await ActiveProfileResolver.GetActiveAsync(_dbContext, cancellationToken);
            if (profile is null)
            {
                return NotFound(new { error = "Nenhum perfil ativo e nenhum inventoryText informado." });
            }

            inventoryText = profile.RawText ?? string.Empty;
            profileId = profile.Id;
        }

        var report = await _evidenceAdvisory.CheckAsync(inventoryText, terms, cancellationToken);
        return Ok(new
        {
            provider = report.Provider,
            available = report.Available,
            reason = report.Reason,
            profileId,
            advisoryOnly = true,
            items = report.Items.Select(i => new
            {
                term = i.Term,
                probability = i.Probability,
                verdict = i.Verdict
            })
        });
    }
}
