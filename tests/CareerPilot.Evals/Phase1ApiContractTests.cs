using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using CareerPilot.Api.Data;
using CareerPilot.Api.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CareerPilot.Evals;

/// <summary>
/// Contrato HTTP da fase 1 (specs 001/002): os endpoints que o frontend
/// vai consumir, com banco temporário e IA fake — sem tocar no banco do
/// usuário nem chamar provedor real.
/// </summary>
public class Phase1ApiContractTests
{
    private sealed class StubChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant,
                """{"carta_apresentacao":"Prezada equipe,\n\nDesenvolvo APIs com C# e React.\n\nAlex Example"}""")));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class ApiFactory : WebApplicationFactory<Program>
    {
        private readonly string _dbPath =
            Path.Combine(Path.GetTempPath(), $"careerpilot-phase1-{Guid.NewGuid():N}.db");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                var dbDescriptor = services.SingleOrDefault(
                    d => d.ServiceType == typeof(DbContextOptions<CareerPilotDbContext>));
                if (dbDescriptor is not null) services.Remove(dbDescriptor);
                services.AddDbContext<CareerPilotDbContext>(options =>
                    options.UseSqlite($"Data Source={_dbPath}"));

                var chatDescriptor = services.SingleOrDefault(
                    d => d.ServiceType == typeof(IChatClient));
                if (chatDescriptor is not null) services.Remove(chatDescriptor);
                services.AddSingleton<IChatClient>(new StubChatClient());
            });
        }

        public async Task<int> SeedJobAsync()
        {
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CareerPilotDbContext>();
            var profile = new UserProfile
            {
                FullName = "Alex Example",
                Email = "alex@example.com",
                SourceType = "json",
                IsActive = true,
                RawText = "C# e React em producao. Ingles avancado."
            };
            db.UserProfiles.Add(profile);
            await db.SaveChangesAsync();
            var job = new JobOffer
            {
                Title = "Pessoa Desenvolvedora .NET",
                Company = "Acme",
                Description = "Desenvolvimento de aplicacoes web com C# e React em equipe remota.",
                UserProfileId = profile.Id,
                RequirementsJson = """{"stack":["C#","React","Kafka"]}"""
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

    private static byte[] ResumePdf() => SyntheticPdf.Build(
    [
        [
            ("Alex Example - alex@example.com - linkedin.com/in/alexexample", 40, 740),
            ("Experiencia profissional com C# e React em producao", 40, 720),
            ("Desenvolvi APIs e reduzi latencia em 40% para usuarios", 40, 700)
        ]
    ]);

    [Fact]
    public async Task PostAtsChecker_WithJobId_ShouldReturnReportWithKeywords()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var jobId = await factory.SeedJobAsync();

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(ResumePdf());
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(fileContent, "file", "curriculo.pdf");
        form.Add(new StringContent(jobId.ToString()), "jobId");

        var response = await client.PostAsync("/api/ats-checker", form);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("score").GetInt32() >= 0);
        Assert.Equal(1, body.GetProperty("pageCount").GetInt32());
        Assert.Equal(jobId, body.GetProperty("jobId").GetInt32());
        var keywords = body.GetProperty("keywords");
        Assert.Equal(3, keywords.GetProperty("total").GetInt32());
        Assert.Contains(keywords.GetProperty("missing").EnumerateArray(),
            item => item.GetString() == "Kafka");
        var checks = body.GetProperty("checks").EnumerateArray().ToList();
        Assert.Contains(checks, c => c.GetProperty("code").GetString() == "keywords");
        Assert.Contains(checks, c => c.GetProperty("code").GetString() == "extractable_text");
    }

    [Fact]
    public async Task PostAtsChecker_NonPdf_ShouldReturn400WithCode()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("nao e pdf")),
            "file", "curriculo.pdf");

        var response = await client.PostAsync("/api/ats-checker", form);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("not_a_pdf", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task PostAtsChecker_UnknownJob_ShouldReturn404WithCode()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();

        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(ResumePdf()), "file", "curriculo.pdf");
        form.Add(new StringContent("999"), "jobId");

        var response = await client.PostAsync("/api/ats-checker", form);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("job_not_found", body.GetProperty("code").GetString());
    }

    [Fact]
    public async Task PostCoverLetter_ShouldReturnLetterAndPersistInFitAnalysis()
    {
        using var factory = new ApiFactory();
        var client = factory.CreateClient();
        var jobId = await factory.SeedJobAsync();

        var response = await client.PostAsync(
            $"/api/jobs/{jobId}/cover-letter", content: null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(jobId, body.GetProperty("jobId").GetInt32());
        Assert.Equal("pt", body.GetProperty("language").GetString());
        Assert.Contains("Prezada equipe",
            body.GetProperty("coverLetter").GetString());
        Assert.Equal(0,
            body.GetProperty("removedUnevidencedTerms").GetArrayLength());

        var job = await client.GetFromJsonAsync<JsonElement>($"/api/jobs/{jobId}");
        Assert.Contains("Prezada equipe",
            job.GetProperty("fitAnalysis")
                .GetProperty("carta_apresentacao").GetString());
    }
}
