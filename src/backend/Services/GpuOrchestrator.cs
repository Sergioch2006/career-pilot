using System.Diagnostics;
using System.Net.Sockets;
using CareerPilot.Api.Options;
using Microsoft.Extensions.Options;

namespace CareerPilot.Api.Services;

public record GpuEnsureResult(bool Ready, string? Reason)
{
    public static readonly GpuEnsureResult Ok = new(true, null);
    public static GpuEnsureResult NotReady(string reason) => new(false, reason);
}

public record GpuStatus(
    bool KevListening,
    bool KevStartedByUs,
    int KevInFlight,
    DateTimeOffset? KevLastUseUtc,
    bool MagnitudeListening,
    bool MagnitudeStartedByUs,
    int MagnitudeInFlight,
    DateTimeOffset? MagnitudeLastUseUtc,
    long? VramUsedMiB);

/// <summary>
/// Orquestrador sequencial de GPU: Kev e Magnitude nunca residentes juntos.
/// - Lote de decisão pede o Kev: se o Magnitude estiver ativo (processo do
///   o usuário), não mata nem contende — retorna gpu_busy_magnitude e o Kev
///   cai para fallback advisory.
/// - Tarefa local de prep pede o Magnitude: se o Kev residente foi subido
///   por nós, espera o lote em andamento terminar, para o Kev, libera a
///   VRAM e sobe o Magnitude. Kev manual do usuário nunca é parado.
/// - Idle-stop para o que nós subimos após o tempo sem uso configurado.
/// Concorrência: um semaphore serializa subir/parar; contadores de uso
/// (Begin*Use) impedem idle-stop no meio de um lote e double-start.
/// </summary>
public interface IGpuOrchestrator
{
    Task<GpuEnsureResult> EnsureKevAsync(CancellationToken cancellationToken = default);
    Task<GpuEnsureResult> EnsureMagnitudeAsync(CancellationToken cancellationToken = default);
    Task<bool> StopKevAsync(bool force = false, CancellationToken cancellationToken = default);
    Task<bool> StopMagnitudeAsync(bool force = false, CancellationToken cancellationToken = default);
    Task TryIdleStopAsync(CancellationToken cancellationToken = default);
    IDisposable BeginKevUse();
    IDisposable BeginMagnitudeUse();
    GpuStatus GetStatus();
}

/// <summary>Seam de processo/porta/VRAM para testes sem GPU nem processos reais.</summary>
public interface ILocalProcessControl
{
    bool IsListening(int port);
    bool IsRunning(int pid);
    int StartProcess(string fileName, string arguments);
    void KillTree(int pid);
    long? VramUsedMiB();
    bool RunAndWait(string fileName, string arguments, TimeSpan timeout);
}

public class LocalProcessControl : ILocalProcessControl
{
    public bool IsListening(int port)
    {
        try
        {
            using var client = new TcpClient();
            var connect = client.ConnectAsync("127.0.0.1", port);
            return connect.Wait(TimeSpan.FromMilliseconds(300)) && client.Connected;
        }
        catch
        {
            return false;
        }
    }

    public bool IsRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch
        {
            return false;
        }
    }

    public int StartProcess(string fileName, string arguments)
    {
        var process = Process.Start(new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        }) ?? throw new InvalidOperationException($"Falha ao iniciar {fileName}.");
        // Drena stdout/stderr para o processo filho nunca bloquear em pipe cheio.
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process.Id;
    }

    public void KillTree(int pid)
    {
        try
        {
            using var killer = Process.Start(new ProcessStartInfo
            {
                FileName = "taskkill.exe",
                Arguments = $"/PID {pid} /T /F",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            killer?.WaitForExit(30_000);
        }
        catch
        {
            // Melhor esforço: quem chama confere a porta depois.
        }
    }

    public long? VramUsedMiB()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = "nvidia-smi.exe",
                Arguments = "--query-gpu=memory.used --format=csv,noheader,nounits",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (process is null) return null;
            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(10_000)) return null;
            var first = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            return long.TryParse(first?.Trim(), out var mib) ? mib : null;
        }
        catch
        {
            return null;
        }
    }

    public bool RunAndWait(string fileName, string arguments, TimeSpan timeout)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (process is null) return false;
            process.OutputDataReceived += (_, _) => { };
            process.ErrorDataReceived += (_, _) => { };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            return process.WaitForExit((int)timeout.TotalMilliseconds) && process.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}

public class GpuOrchestrator : IGpuOrchestrator
{
    private readonly ILocalProcessControl _control;
    private readonly DecisionOptions _decision;
    private readonly GpuOptions _gpu;
    private readonly ILogger<GpuOrchestrator>? _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private int _kevInFlight;
    private int _magnitudeInFlight;
    private int? _kevPid;
    private int? _magnitudePid;
    private DateTimeOffset? _kevLastUseUtc;
    private DateTimeOffset? _magnitudeLastUseUtc;

    /// <summary>Relógio substituível em testes.</summary>
    public Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;

    public GpuOrchestrator(
        ILocalProcessControl control,
        IOptions<DecisionOptions>? decisionOptions = null,
        IOptions<GpuOptions>? gpuOptions = null,
        ILogger<GpuOrchestrator>? logger = null)
    {
        _control = control;
        _decision = decisionOptions?.Value ?? new DecisionOptions();
        _gpu = gpuOptions?.Value ?? new GpuOptions();
        _logger = logger;
    }

    /// <summary>Teste nunca sobe processo de GPU real: host de teste
    /// (WebApplicationFactory/testhost) só usa o que já estiver escutando.</summary>
    private bool IsTestHost =>
        _control is LocalProcessControl &&
        Process.GetCurrentProcess().ProcessName.Contains("testhost", StringComparison.OrdinalIgnoreCase);

    private int KevPort =>
        Uri.TryCreate(_decision.BaseUrl, UriKind.Absolute, out var uri) ? uri.Port : 8009;

    private TimeSpan PollInterval => TimeSpan.FromMilliseconds(Math.Max(10, _gpu.PollIntervalMs));

    public IDisposable BeginKevUse() => new UseScope(
        () => Interlocked.Increment(ref _kevInFlight),
        () =>
        {
            Interlocked.Decrement(ref _kevInFlight);
            _kevLastUseUtc = Clock();
        });

    public IDisposable BeginMagnitudeUse() => new UseScope(
        () => Interlocked.Increment(ref _magnitudeInFlight),
        () =>
        {
            Interlocked.Decrement(ref _magnitudeInFlight);
            _magnitudeLastUseUtc = Clock();
        });

    private sealed class UseScope : IDisposable
    {
        private readonly Action _end;
        private int _disposed;

        public UseScope(Action begin, Action end)
        {
            begin();
            _end = end;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) _end();
        }
    }

    public async Task<GpuEnsureResult> EnsureKevAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_control.IsListening(KevPort))
            {
                _kevLastUseUtc = Clock();
                return GpuEnsureResult.Ok;
            }

            if (IsTestHost) return GpuEnsureResult.NotReady("test_host");

            // Magnitude ativo (não fomos nós: se fosse, Kev não estaria
            // sendo pedido com ele residente sem passar por aqui): nunca
            // matar nem conteder — fallback advisory.
            if (_control.IsListening(_gpu.MagnitudePort))
            {
                _logger?.LogInformation(
                    "GPU: Magnitude ativo na porta {Port}; Kev não sobe (fallback).", _gpu.MagnitudePort);
                return GpuEnsureResult.NotReady("gpu_busy_magnitude");
            }

            if (_control.VramUsedMiB() is { } vram && vram > _gpu.VramBusyThresholdMiB)
            {
                _logger?.LogInformation(
                    "GPU: VRAM ocupada ({VramMiB} MiB); Kev não sobe (fallback).", vram);
                return GpuEnsureResult.NotReady("gpu_busy_vram");
            }

            if (!File.Exists(_decision.StartScriptPath))
            {
                return GpuEnsureResult.NotReady("start_script_missing");
            }

            _logger?.LogInformation("GPU: subindo Kev via {Script}.", _decision.StartScriptPath);
            _kevPid = _control.StartProcess(
                "powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -File \"{_decision.StartScriptPath}\"");
            _kevLastUseUtc = Clock();

            var ready = await WaitListeningAsync(
                KevPort, _kevPid, TimeSpan.FromSeconds(Math.Max(10, _decision.StartupTimeoutSeconds)),
                cancellationToken);
            if (!ready)
            {
                _logger?.LogWarning("GPU: Kev não escutou a tempo; parando o processo que subimos.");
                if (_kevPid is { } pid) _control.KillTree(pid);
                _kevPid = null;
                return GpuEnsureResult.NotReady("start_timeout");
            }

            _logger?.LogInformation("GPU: Kev pronto na porta {Port}.", KevPort);
            return GpuEnsureResult.Ok;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<GpuEnsureResult> EnsureMagnitudeAsync(CancellationToken cancellationToken = default)
    {
        if (!_gpu.MagnitudeAutoStart)
        {
            return _control.IsListening(_gpu.MagnitudePort)
                ? GpuEnsureResult.Ok
                : GpuEnsureResult.NotReady("magnitude_autostart_disabled");
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_control.IsListening(_gpu.MagnitudePort))
            {
                _magnitudeLastUseUtc = Clock();
                RequestMagnitudeModelLoad();
                return GpuEnsureResult.Ok;
            }

            if (IsTestHost) return GpuEnsureResult.NotReady("test_host");

            if (_control.IsListening(KevPort))
            {
                if (_kevPid is null)
                {
                    // Kev manual do usuário: nunca parar.
                    _logger?.LogInformation("GPU: Kev manual ativo; Magnitude não sobe por cima.");
                    return GpuEnsureResult.NotReady("gpu_busy_kev");
                }

                // Espera o lote de decisão em andamento terminar.
                var deadline = DateTimeOffset.UtcNow + TimeSpan.FromMinutes(2);
                while (Volatile.Read(ref _kevInFlight) > 0 && DateTimeOffset.UtcNow < deadline)
                {
                    await Task.Delay(PollInterval, cancellationToken);
                }

                if (Volatile.Read(ref _kevInFlight) > 0)
                {
                    return GpuEnsureResult.NotReady("kev_busy");
                }

                _logger?.LogInformation("GPU: parando Kev (nosso) para liberar VRAM ao Magnitude.");
                await StopKevLockedAsync();
            }

            if (_control.VramUsedMiB() is { } vram && vram > _gpu.VramBusyThresholdMiB)
            {
                _logger?.LogInformation(
                    "GPU: VRAM ocupada ({VramMiB} MiB); Magnitude não sobe.", vram);
                return GpuEnsureResult.NotReady("gpu_busy_vram");
            }

            var cli = Environment.ExpandEnvironmentVariables(_gpu.MagnitudeCliPath);
            if (!File.Exists(cli))
            {
                return GpuEnsureResult.NotReady("magnitude_cli_missing");
            }

            _logger?.LogInformation("GPU: subindo Magnitude (serve) via {Cli}.", cli);
            _magnitudePid = _control.StartProcess(cli, "serve");
            _magnitudeLastUseUtc = Clock();

            var ready = await WaitListeningAsync(
                _gpu.MagnitudePort, _magnitudePid,
                TimeSpan.FromSeconds(Math.Max(10, _gpu.MagnitudeStartupTimeoutSeconds)),
                cancellationToken);
            if (!ready)
            {
                _logger?.LogWarning("GPU: Magnitude não escutou a tempo; parando o processo que subimos.");
                if (_magnitudePid is { } pid) _control.KillTree(pid);
                _magnitudePid = null;
                return GpuEnsureResult.NotReady("start_timeout");
            }

            RequestMagnitudeModelLoad();

            _logger?.LogInformation("GPU: Magnitude pronto na porta {Port}.", _gpu.MagnitudePort);
            return GpuEnsureResult.Ok;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> StopKevAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_kevPid is null) return false; // não é nosso: nunca parar
            if (!force && Volatile.Read(ref _kevInFlight) > 0) return false;
            await StopKevLockedAsync();
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<bool> StopMagnitudeAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_magnitudePid is null) return false;
            if (!force && Volatile.Read(ref _magnitudeInFlight) > 0) return false;
            await StopMagnitudeLockedAsync();
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task TryIdleStopAsync(CancellationToken cancellationToken = default)
    {
        var now = Clock();

        if (_decision.IdleStopMinutes > 0 && _kevPid is not null &&
            Volatile.Read(ref _kevInFlight) == 0 &&
            _kevLastUseUtc is { } kevLast &&
            now - kevLast > TimeSpan.FromMinutes(_decision.IdleStopMinutes))
        {
            _logger?.LogInformation("GPU: idle-stop do Kev após {Minutes} min sem uso.",
                _decision.IdleStopMinutes);
            await StopKevAsync(cancellationToken: cancellationToken);
        }

        if (_gpu.MagnitudeIdleStopMinutes > 0 && _magnitudePid is not null &&
            Volatile.Read(ref _magnitudeInFlight) == 0 &&
            _magnitudeLastUseUtc is { } magnitudeLast &&
            now - magnitudeLast > TimeSpan.FromMinutes(_gpu.MagnitudeIdleStopMinutes))
        {
            _logger?.LogInformation("GPU: idle-stop do Magnitude após {Minutes} min sem uso.",
                _gpu.MagnitudeIdleStopMinutes);
            await StopMagnitudeAsync(cancellationToken: cancellationToken);
        }
    }

    public GpuStatus GetStatus() => new(
        _control.IsListening(KevPort),
        _kevPid is not null,
        Volatile.Read(ref _kevInFlight),
        _kevLastUseUtc,
        _control.IsListening(_gpu.MagnitudePort),
        _magnitudePid is not null,
        Volatile.Read(ref _magnitudeInFlight),
        _magnitudeLastUseUtc,
        _control.VramUsedMiB());

    private void RequestMagnitudeModelLoad()
    {
        if (string.IsNullOrWhiteSpace(_gpu.MagnitudeModelId)) return;
        var cli = Environment.ExpandEnvironmentVariables(_gpu.MagnitudeCliPath);
        if (!File.Exists(cli)) return;
        _logger?.LogInformation("GPU: pedindo carga do modelo Magnitude {ModelId}.", _gpu.MagnitudeModelId);
        _control.RunAndWait(cli, $"models load \"{_gpu.MagnitudeModelId}\"", TimeSpan.FromMinutes(1));
    }

    private async Task StopKevLockedAsync()
    {
        if (_kevPid is { } pid)
        {
            _control.KillTree(pid);
            _kevPid = null;
            await WaitPortFreeAsync(KevPort);
            _logger?.LogInformation("GPU: Kev parado; VRAM liberada.");
        }
    }

    private async Task StopMagnitudeLockedAsync()
    {
        if (_magnitudePid is { } pid)
        {
            // Descarrega o modelo primeiro (libera VRAM), depois o serve nosso.
            var cli = Environment.ExpandEnvironmentVariables(_gpu.MagnitudeCliPath);
            if (File.Exists(cli))
            {
                _control.RunAndWait(cli, "models stop", TimeSpan.FromMinutes(1));
            }

            _control.KillTree(pid);
            _magnitudePid = null;
            await WaitPortFreeAsync(_gpu.MagnitudePort);
            _logger?.LogInformation("GPU: Magnitude parado; VRAM liberada.");
        }
    }

    private async Task<bool> WaitListeningAsync(
        int port, int? pid, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (_control.IsListening(port)) return true;
            if (pid is { } p && !_control.IsRunning(p))
            {
                // Processo morreu; última chance na porta antes de desistir.
                return _control.IsListening(port);
            }

            await Task.Delay(PollInterval, cancellationToken);
        }

        return _control.IsListening(port);
    }

    private async Task WaitPortFreeAsync(int port)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(60);
        while (DateTimeOffset.UtcNow < deadline && _control.IsListening(port))
        {
            await Task.Delay(PollInterval);
        }
    }
}
