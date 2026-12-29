using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CareerPilot.Api.Data;
using CareerPilot.Api.DTOs;
using CareerPilot.Api.Models;
using CareerPilot.Api.Options;
using CareerPilot.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace CareerPilot.Evals;

/// <summary>
/// Importação em lote da integração: idempotência por ExternalId, quarentena
/// por item, análise só das aprovadas e outbox versionado. Analisador e ATS
/// são fakes determinísticos — nenhum teste chama LLM (princípios do
/// CaseFlow QA Lab, ver TEST-PLAN.md).
/// </summary>
public class JobImportTests
{
    private sealed class FakeAnalyzer : IJobFitAnalyzerService
    {
        public int ReanalyzeCalls { get; private set; }
        private readonly CareerPilotDbContext _db;

        public FakeAnalyzer(CareerPilotDbContext db) => _db = db;

        public Task<JobOfferAnalysisResponse> AnalyzeAndSaveAsync(
            AnalyzeJobOfferRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Importação não deve analisar via AnalyzeAndSave.");

        public Task<JobOfferAnalysisResponse> GenerateRecruiterReplyAsync(
            int jobId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async Task ReanalyzeExistingAsync(
            int jobId, int profileId, CancellationToken cancellationToken = default)
        {
            ReanalyzeCalls++;
            var job = await _db.JobOffers.FirstAsync(j => j.Id == jobId, cancellationToken);
            job.UserProfileId = profileId;
            job.FitScore = 87m;
            job.FitAnalysisJson = """{"match_score":87,"gaps_e_estudos":[{"topico":"Kafka","prioridade":"alta","plano_estudo":"Estudar Kafka"}]}""";
            job.AnalysisStatus = "UpToDate";
            await _db.SaveChangesAsync(cancellationToken);
        }
    }

    private sealed class FakeAts : IAtsResumeService
    {
        public Task<AtsResumeResult> GenerateAndSaveAsync(int jobId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<AtsResumeOutput> GenerateCustomAsync(
            int jobId,
            IReadOnlyList<int>? milestoneIds,
            string format,
            bool forceRegenerate = false,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new AtsResumeOutput(
                format, "ats.pdf", "pt-BR", "<html></html>", null,
                System.Text.Encoding.UTF8.GetBytes("%PDF-fake"), false, DateTime.UtcNow));
    }

    private sealed class ImportFactory : WebApplicationFactory<Program>
    {
        public string RootDir { get; } =
            Path.Combine(Path.GetTempPath(), $"careerpilot-import-{Guid.NewGuid():N}");
        public string InboxDir => Path.Combine(RootDir, "inbox");
        public string OutboxDir => Path.Combine(RootDir, "outbox");
        private string DbPath => Path.Combine(RootDir, "test.db");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            Directory.CreateDirectory(InboxDir);
            Directory.CreateDirectory(OutboxDir);
            builder.ConfigureServices(services =>
            {
                var descriptor = services.SingleOrDefault(
                    d => d.ServiceType == typeof(DbContextOptions<CareerPilotDbContext>));
                if (descriptor is not null) services.Remove(descriptor);
                services.AddDbContext<CareerPilotDbContext>(options =>
                    options.UseSqlite($"Data Source={DbPath}"));

                services.PostConfigure<IntegrationOptions>(o =>
                {
                    o.InboxPath = InboxDir;
                    o.OutboxPath = OutboxDir;
                    o.PollSeconds = 3600;
                });

                Replace<IJobFitAnalyzerService>(services, sp =>
                    new FakeAnalyzer(sp.GetRequiredService<CareerPilotDbContext>()));
                Replace<IAtsResumeService>(services, _ => new FakeAts());
            });
        }

        private static void Replace<T>(IServiceCollection services, Func<IServiceProvider, T> factory)
            where T : class
        {
            var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(T));
            if (descriptor is not null) services.Remove(descriptor);
            services.AddScoped(factory);
        }

        public async Task SeedActiveProfileAsync()
        {
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CareerPilotDbContext>();
            db.UserProfiles.Add(new UserProfile
            {
                FullName = "Alex Example",
                SourceType = "json",
                RawText = "Senior .NET",
                IsActive = true
            });
            await db.SaveChangesAsync();
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(RootDir)) Directory.Delete(RootDir, recursive: true);
        }
    }

    private static ImportJobItem Item(string externalId, string? verdict = "Elegível") => new(
        externalId,
        "Senior .NET Developer",
        "Acme",
        "https://example.com/jobs/1",
        "Descrição completa da vaga remota .NET",
        SourceMailbox: "Gmail",
        SourcePlatform: "LinkedIn",
        SourceSubject: "Alerta de vaga",
        WorkModel: "Remoto",
        TriageVerdict: verdict);

    [Fact]
    public async Task Import_ShouldBeIdempotentAndQuarantineMalformedItem()
    {
        using var factory = new ImportFactory();
        var client = factory.CreateClient();
        var request = new ImportJobsRequest(
            [Item("gmail:1"), Item("gmail:1"), Item("gmail:2") with { Description = "" }]);

        var response = await client.PostAsJsonAsync("/api/jobs/import", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var results = body.GetProperty("results").EnumerateArray().ToList();
        Assert.Equal("created", results[0].GetProperty("status").GetString());
        Assert.Equal("duplicate", results[1].GetProperty("status").GetString());
        Assert.Equal(results[0].GetProperty("jobId").GetInt32(), results[1].GetProperty("jobId").GetInt32());
        Assert.Equal("quarantined", results[2].GetProperty("status").GetString());
        Assert.Contains("description", results[2].GetProperty("error").GetString());

        var jobs = await client.GetFromJsonAsync<JsonElement>("/api/jobs");
        var job = Assert.Single(jobs.EnumerateArray());
        Assert.Equal("PendingAnalysis", job.GetProperty("analysisStatus").GetString());
        Assert.True(File.Exists(Path.Combine(factory.OutboxDir, "gmail_1.json")));
    }

    [Fact]
    public async Task Import_AnalyzeApproved_ShouldAnalyzeOnlyEligibleAndWriteOutboxWithAts()
    {
        using var factory = new ImportFactory();
        var client = factory.CreateClient();
        await factory.SeedActiveProfileAsync();
        var request = new ImportJobsRequest(
            [Item("gmail:ok"), Item("gmail:no", verdict: "Inelegível: híbrido")],
            AnalyzeApproved: true,
            GenerateAts: true);

        var response = await client.PostAsJsonAsync("/api/jobs/import", request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var results = body.GetProperty("results").EnumerateArray().ToList();
        Assert.Equal("analyzed", results[0].GetProperty("status").GetString());
        Assert.Equal(87m, results[0].GetProperty("fitScore").GetDecimal());
        Assert.Equal("created", results[1].GetProperty("status").GetString());

        var outbox = JsonDocument.Parse(
            await File.ReadAllTextAsync(Path.Combine(factory.OutboxDir, "gmail_ok.json"))).RootElement;
        Assert.Equal(1, outbox.GetProperty("version").GetInt32());
        Assert.Equal("analyzed", outbox.GetProperty("status").GetString());
        Assert.Equal(87m, outbox.GetProperty("fitScore").GetDecimal());
        Assert.Equal("Kafka", outbox.GetProperty("gaps")[0].GetProperty("topico").GetString());
        // Contrato do outbox travado por golden file: mudar chave exige
        // atualizar tests/Golden/outbox-analyzed.json conscientemente.
        var golden = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "Golden", "outbox-analyzed.json"))).RootElement;
        Assert.Equal(
            golden.EnumerateObject().Select(p => p.Name).OrderBy(n => n),
            outbox.EnumerateObject().Select(p => p.Name).OrderBy(n => n));
        Assert.Equal(
            golden.GetProperty("origin").EnumerateObject().Select(p => p.Name).OrderBy(n => n),
            outbox.GetProperty("origin").EnumerateObject().Select(p => p.Name).OrderBy(n => n));

        Assert.True(File.Exists(Path.Combine(factory.OutboxDir, "gmail_ok-ats.pdf")));
        Assert.False(File.Exists(Path.Combine(factory.OutboxDir, "gmail_no-ats.pdf")));
    }

    [Fact]
    public async Task InboxWatcher_ValidFileProcessed_MalformedQuarantined()
    {
        using var factory = new ImportFactory();
        _ = factory.CreateClient();
        await factory.SeedActiveProfileAsync();

        var watcher = new InboxWatcherService(
            factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new IntegrationOptions
            {
                InboxPath = factory.InboxDir,
                OutboxPath = factory.OutboxDir
            }),
            NullLogger<InboxWatcherService>.Instance);

        var validPath = Path.Combine(factory.InboxDir, "lote.json");
        await File.WriteAllTextAsync(validPath, JsonSerializer.Serialize(
            new ImportJobsRequest([Item("gmail:watcher")])));
        await watcher.ProcessFileAsync(validPath, CancellationToken.None);

        Assert.False(File.Exists(validPath));
        Assert.Single(Directory.EnumerateFiles(Path.Combine(factory.InboxDir, "processed")));
        Assert.True(File.Exists(Path.Combine(factory.OutboxDir, "gmail_watcher.json")));

        var badPath = Path.Combine(factory.InboxDir, "quebrado.json");
        await File.WriteAllTextAsync(badPath, "{ isto nao e json");
        await watcher.ProcessFileAsync(badPath, CancellationToken.None);

        Assert.False(File.Exists(badPath));
        var quarantined = Directory.EnumerateFiles(Path.Combine(factory.InboxDir, "quarantine"))
            .Where(f => f.EndsWith(".json"))
            .ToList();
        Assert.Single(quarantined);
        Assert.True(File.Exists(quarantined[0] + ".error.txt"));
    }
}
