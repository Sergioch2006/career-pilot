namespace CareerPilot.Api.Services;

/// <summary>
/// Rede de segurança do ciclo de vida GPU: a cada 30 s, para Kev/Magnitude
/// que nós subimos e ficaram ociosos além do configurado, liberando a VRAM.
/// Processo manual do usuário nunca é parado (o orquestrador só para o que
/// ele mesmo subiu).
/// </summary>
public class GpuIdleStopService : BackgroundService
{
    private readonly IGpuOrchestrator _gpu;
    private readonly ILogger<GpuIdleStopService>? _logger;

    public GpuIdleStopService(IGpuOrchestrator gpu, ILogger<GpuIdleStopService>? logger = null)
    {
        _gpu = gpu;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await _gpu.TryIdleStopAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "GPU idle-stop falhou; tentando no próximo ciclo.");
            }
        }
    }
}
