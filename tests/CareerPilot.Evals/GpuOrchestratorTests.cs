using System.Net;
using System.Text;
using CareerPilot.Api.Options;
using CareerPilot.Api.Services;
using Microsoft.Extensions.Options;
using Xunit;

namespace CareerPilot.Evals;

/// <summary>
/// Orquestrador sequencial de GPU com controle de processo falso:
/// Kev e Magnitude nunca juntos, nunca matar processo manual, idle-stop
/// só do que nós subimos, sem double-start sob concorrência.
/// </summary>
public class GpuOrchestratorTests : IDisposable
{
    private sealed class FakeControl : ILocalProcessControl
    {
        public HashSet<int> Listening { get; } = [];
        public Dictionary<int, int> PidPorts { get; } = [];
        public List<int> Killed { get; } = [];
        public List<string> Started { get; } = [];
        public long? Vram { get; set; } = 900;
        private int _nextPid = 1000;

        public bool IsListening(int port) => Listening.Contains(port);
        public bool IsRunning(int pid) => PidPorts.ContainsKey(pid);

        public int StartProcess(string fileName, string arguments)
        {
            var pid = _nextPid++;
            Started.Add($"{fileName} {arguments}");
            // powershell (start-kev.ps1) -> 8009; magnitude serve -> 10100
            var port = fileName.Contains("powershell") ? 8009 : 10100;
            PidPorts[pid] = port;
            Listening.Add(port);
            return pid;
        }

        public void KillTree(int pid)
        {
            Killed.Add(pid);
            if (PidPorts.Remove(pid, out var port)) Listening.Remove(port);
        }

        public long? VramUsedMiB() => Vram;
        public bool RunAndWait(string fileName, string arguments, TimeSpan timeout) => true;
    }

    private readonly string _tempFile = Path.GetTempFileName();

    public void Dispose() => File.Delete(_tempFile);

    private (GpuOrchestrator Orchestrator, FakeControl Control) Create(
        DecisionOptions? decision = null, GpuOptions? gpu = null)
    {
        var control = new FakeControl();
        decision ??= new DecisionOptions();
        decision.StartScriptPath = _tempFile;
        gpu ??= new GpuOptions();
        gpu.MagnitudeCliPath = _tempFile;
        gpu.PollIntervalMs = 10;
        var orchestrator = new GpuOrchestrator(
            control, Options.Create(decision), Options.Create(gpu));
        return (orchestrator, control);
    }

    [Fact]
    public async Task EnsureKev_StartsWhenGpuFree_AndReusesWhenListening()
    {
        var (orchestrator, control) = Create();

        var first = await orchestrator.EnsureKevAsync();
        var second = await orchestrator.EnsureKevAsync();

        Assert.True(first.Ready);
        Assert.True(second.Ready);
        Assert.Single(control.Started);
        Assert.True(orchestrator.GetStatus().KevStartedByUs);
    }

    [Fact]
    public async Task EnsureKev_MagnitudeActive_FallsBackWithoutKilling()
    {
        var (orchestrator, control) = Create();
        control.Listening.Add(10100); // Magnitude manual do usuário

        var result = await orchestrator.EnsureKevAsync();

        Assert.False(result.Ready);
        Assert.Equal("gpu_busy_magnitude", result.Reason);
        Assert.Empty(control.Started);
        Assert.Empty(control.Killed);
    }

    [Fact]
    public async Task EnsureKev_VramBusy_FallsBack()
    {
        var (orchestrator, control) = Create();
        control.Vram = 11000;

        var result = await orchestrator.EnsureKevAsync();

        Assert.False(result.Ready);
        Assert.Equal("gpu_busy_vram", result.Reason);
        Assert.Empty(control.Started);
    }

    [Fact]
    public async Task EnsureMagnitude_EvictsOurKev_NeverBothResident()
    {
        var (orchestrator, control) = Create();
        await orchestrator.EnsureKevAsync();
        Assert.Contains(8009, control.Listening);

        var result = await orchestrator.EnsureMagnitudeAsync();

        Assert.True(result.Ready);
        Assert.DoesNotContain(8009, control.Listening);
        Assert.Contains(10100, control.Listening);
        Assert.Single(control.Killed);
    }

    [Fact]
    public async Task EnsureMagnitude_ManualKev_NeverKilled()
    {
        var (orchestrator, control) = Create();
        control.Listening.Add(8009); // Kev manual, não nosso

        var result = await orchestrator.EnsureMagnitudeAsync();

        Assert.False(result.Ready);
        Assert.Equal("gpu_busy_kev", result.Reason);
        Assert.Empty(control.Killed);
        Assert.Empty(control.Started);
    }

    [Fact]
    public async Task Stop_OnlyStopsWhatWeStarted()
    {
        var (orchestrator, control) = Create();
        control.Listening.Add(8009);

        Assert.False(await orchestrator.StopKevAsync(force: true));
        Assert.Empty(control.Killed);

        control.Listening.Remove(8009);
        await orchestrator.EnsureKevAsync();
        Assert.True(await orchestrator.StopKevAsync(force: true));
        Assert.DoesNotContain(8009, control.Listening);
    }

    [Fact]
    public async Task IdleStop_StopsOurKevAfterIdle_NotDuringUse()
    {
        var (orchestrator, control) = Create(
            decision: new DecisionOptions { IdleStopMinutes = 10 });
        var now = DateTimeOffset.UtcNow;
        orchestrator.Clock = () => now;

        await orchestrator.EnsureKevAsync();
        using (orchestrator.BeginKevUse())
        {
            now += TimeSpan.FromMinutes(30);
            await orchestrator.TryIdleStopAsync();
            Assert.Contains(8009, control.Listening); // em uso: não para
        }

        // BeginKevUse atualizou o último uso ao sair; avança além do idle.
        now += TimeSpan.FromMinutes(11);
        await orchestrator.TryIdleStopAsync();
        Assert.DoesNotContain(8009, control.Listening);
    }

    [Fact]
    public async Task EnsureKev_ConcurrentBatches_StartOnce()
    {
        var (orchestrator, control) = Create();

        var results = await Task.WhenAll(
            orchestrator.EnsureKevAsync(),
            orchestrator.EnsureKevAsync(),
            orchestrator.EnsureKevAsync());

        Assert.All(results, r => Assert.True(r.Ready));
        Assert.Single(control.Started);
    }

    [Fact]
    public async Task EvidenceAdvisory_LongInventory_SendsFocusedExcerpt()
    {
        string? sentBody = null;
        var handler = new StubHttpHandler(async request =>
        {
            sentBody = await request.Content!.ReadAsStringAsync();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{ "answers": { "q0": { "type": "noul", "noul": 0.9 } } }""",
                    Encoding.UTF8, "application/json")
            };
        });
        var provider = new KevDecisionProvider(
            new HttpClient(handler),
            Options.Create(new DecisionOptions { AutoStart = false, MaxStateChars = 1000 }));
        var service = new EvidenceAdvisoryService(
            provider, Options.Create(new DecisionOptions { MaxStateChars = 1000 }));

        var filler = string.Join("\n", Enumerable.Range(0, 200)
            .Select(i => $"Paragrafo generico {i} sobre processos administrativos e rotinas."));
        var inventory = filler + "\nSistema corporativo: integracao SAP HANA com Qlik em tempo real.\n" + filler;

        var report = await service.CheckAsync(inventory, ["SAP HANA"]);

        Assert.True(report.Available);
        Assert.NotNull(sentBody);
        Assert.Contains("SAP HANA com Qlik", sentBody);
        Assert.True(sentBody!.Length < 2500,
            $"excerto deveria ser focado, corpo com {sentBody.Length} caracteres");
    }

    private sealed class StubHttpHandler(
        Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) => respond(request);
    }
}
