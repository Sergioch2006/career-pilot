using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CareerPilot.Api.Data;
using CareerPilot.Api.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CareerPilot.Evals;

/// <summary>
/// Testes de contrato HTTP (pirâmide do CaseFlow QA Lab: regra de funil e
/// perfil ativo são contrato de API, não precisam de E2E). Cada teste sobe
/// a API real com banco temporário próprio — independência de dados, sem
/// tocar no banco do usuário e sem chamar provedor de IA.
/// </summary>
public class ApiContractTests
{
    private sealed class ApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _dbPath =
            Path.Combine(Path.GetTempPath(), $"careerpilot-api-{Guid.NewGuid():N}.db");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // Substitui o registro do DbContext: sobrescrever só a
            // connection string via configuração não vence o appsettings
            // no hosting mínimo, e o teste acabaria no banco real.
            builder.ConfigureServices(services =>
            {
                var descriptor = services.SingleOrDefault(
                    d => d.ServiceType == typeof(Microsoft.EntityFrameworkCore.DbContextOptions<CareerPilotDbContext>));
                if (descriptor is not null) services.Remove(descriptor);
                services.AddDbContext<CareerPilotDbContext>(options =>
                    options.UseSqlite($"Data Source={_dbPath}"));
            });
        }

        public async Task<int> SeedJobAsync()
        {
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CareerPilotDbContext>();
            var job = new JobOffer
            {
                Title = "Senior .NET Developer",
                Company = "Acme",
                Description = "Remote .NET role",
                ExternalId = "gmail:msg-42",
                SourceMailbox = "Gmail",
                SourcePlatform = "LinkedIn",
                SourceSubject = "Alerta de vaga: Senior .NET",
                PipelineStatus = PipelineStatuses.Nova,
                WorkModel = "Remoto",
                TriageVerdict = "Elegível"
            };
            db.JobOffers.Add(job);
            await db.SaveChangesAsync();
            return job.Id;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(_dbPath)) File.Delete(_dbPath);
        }
    }

    [Fact]
    public async Task PatchPipelineStatus_ValidTransition_ShouldPersistAndRecordHistory()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var jobId = await factory.SeedJobAsync();

        var response = await client.PatchAsJsonAsync(
            $"/api/jobs/{jobId}/pipeline-status",
            new { status = PipelineStatuses.Candidatado, note = "Candidatura enviada" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(PipelineStatuses.Candidatado, body.GetProperty("pipelineStatus").GetString());

        var history = await client.GetFromJsonAsync<JsonElement>($"/api/jobs/{jobId}/pipeline-history");
        var entry = Assert.Single(history.EnumerateArray());
        Assert.Equal(PipelineStatuses.Nova, entry.GetProperty("fromStatus").GetString());
        Assert.Equal(PipelineStatuses.Candidatado, entry.GetProperty("toStatus").GetString());
        Assert.Equal("Candidatura enviada", entry.GetProperty("note").GetString());
    }

    [Fact]
    public async Task PatchPipelineStatus_InvalidStatus_ShouldReturn400AndKeepStatus()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var jobId = await factory.SeedJobAsync();

        var response = await client.PatchAsJsonAsync(
            $"/api/jobs/{jobId}/pipeline-status",
            new { status = "QualquerCoisa" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var job = await client.GetFromJsonAsync<JsonElement>($"/api/jobs/{jobId}");
        Assert.Equal(PipelineStatuses.Nova, job.GetProperty("pipelineStatus").GetString());
    }

    [Fact]
    public async Task PatchPipelineStatus_UnknownJob_ShouldReturn404()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        var response = await client.PatchAsJsonAsync(
            "/api/jobs/9999/pipeline-status",
            new { status = PipelineStatuses.Avaliando });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetJobs_ShouldExposeOriginAndTriageFields()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        await factory.SeedJobAsync();

        var jobs = await client.GetFromJsonAsync<JsonElement>("/api/jobs");
        var job = Assert.Single(jobs.EnumerateArray());
        Assert.Equal("gmail:msg-42", job.GetProperty("externalId").GetString());
        Assert.Equal("Gmail", job.GetProperty("sourceMailbox").GetString());
        Assert.Equal("LinkedIn", job.GetProperty("sourcePlatform").GetString());
        Assert.Equal("Alerta de vaga: Senior .NET", job.GetProperty("sourceSubject").GetString());
        Assert.Equal("Remoto", job.GetProperty("workModel").GetString());
        Assert.Equal("Elegível", job.GetProperty("triageVerdict").GetString());
    }

    [Fact]
    public async Task ActiveProfile_SwitchAndLatest_ShouldAgree()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        int firstId, secondId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CareerPilotDbContext>();
            var first = new UserProfile { FullName = "Um", SourceType = "json", RawText = "x", IsActive = true };
            var second = new UserProfile { FullName = "Dois", SourceType = "json", RawText = "y" };
            db.UserProfiles.AddRange(first, second);
            await db.SaveChangesAsync();
            firstId = first.Id;
            secondId = second.Id;
        }

        var latestBefore = await client.GetFromJsonAsync<JsonElement>("/api/profiles/latest");
        Assert.Equal(firstId, latestBefore.GetProperty("id").GetInt32());

        var switchResponse = await client.PutAsync($"/api/profiles/{secondId}/active", null);
        Assert.Equal(HttpStatusCode.OK, switchResponse.StatusCode);

        var latestAfter = await client.GetFromJsonAsync<JsonElement>("/api/profiles/latest");
        Assert.Equal(secondId, latestAfter.GetProperty("id").GetInt32());
        Assert.True(latestAfter.GetProperty("isActive").GetBoolean());
    }
}
