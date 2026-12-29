using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CareerPilot.Api.Data;
using CareerPilot.Api.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using System.Runtime.CompilerServices;
using CareerPilot.Api.Services;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CareerPilot.Evals;

/// <summary>
/// Módulo de preparação (Fase 6.1): contrato HTTP e, principalmente,
/// isolamento — praticar aqui não altera perfil, ProfileQA, match nem ATS.
/// </summary>
public class PrepModuleTests
{
    private sealed class PrepFactory : WebApplicationFactory<Program>
    {
        private readonly string _dbPath =
            Path.Combine(Path.GetTempPath(), $"careerpilot-prep-{Guid.NewGuid():N}.db");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                var descriptor = services.SingleOrDefault(
                    d => d.ServiceType == typeof(DbContextOptions<CareerPilotDbContext>));
                if (descriptor is not null) services.Remove(descriptor);
                services.AddDbContext<CareerPilotDbContext>(options =>
                    options.UseSqlite($"Data Source={_dbPath}"));

                foreach (var serviceType in new[] { typeof(IChatClient), typeof(IAiProviderFactory) })
                {
                    var aiDescriptor = services.SingleOrDefault(d => d.ServiceType == serviceType);
                    if (aiDescriptor is not null) services.Remove(aiDescriptor);
                }
                services.AddSingleton<IChatClient, RubricStubChatClient>();
            });
        }

        public async Task SeedAsync()
        {
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<CareerPilotDbContext>();
            var profile = new UserProfile
            {
                FullName = "Alex Example",
                SourceType = "json",
                RawText = "Currículo base",
                IsActive = true
            };
            db.UserProfiles.Add(profile);
            await db.SaveChangesAsync();
            db.ProfileQAs.AddRange(
                new ProfileQA
                {
                    UserProfileId = profile.Id,
                    Question = "Pergunta respondida?",
                    Answer = "Resposta original",
                    Category = "job-gap:Acme",
                    AnsweredAt = DateTime.UtcNow
                },
                new ProfileQA
                {
                    UserProfileId = profile.Id,
                    Question = "Pergunta pendente?",
                    Category = "architecture"
                });
            db.JobOffers.Add(new JobOffer
            {
                Title = "Senior .NET Developer",
                Company = "Acme",
                Description = "Descrição",
                FitScore = 87m,
                FitAnalysisJson = "{\"gaps_e_estudos\":[{\"gap\":\"Kafka\",\"prioridade\":\"alta\"},{\"gap\":\"Kubernetes\",\"prioridade\":\"media\"}]}",
                AtsResumeJson = "{\"cache\":true}",
                AtsResumeFingerprint = "fingerprint-original",
                UserProfileId = profile.Id
            });
            await db.SaveChangesAsync();
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(_dbPath)) File.Delete(_dbPath);
        }
    }

    [Fact]
    public async Task ImportProfileQa_ShouldCopyOnceAndLeaveOriginalsUntouched()
    {
        using var factory = new PrepFactory();
        var client = factory.CreateClient();
        await factory.SeedAsync();

        var first = await client.PostAsync("/api/prep/import-profile-qa", null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, firstBody.GetProperty("imported").GetInt32());
        Assert.Equal(0, firstBody.GetProperty("skipped").GetInt32());

        var second = await client.PostAsync("/api/prep/import-profile-qa", null);
        var secondBody = await second.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, secondBody.GetProperty("imported").GetInt32());
        Assert.Equal(2, secondBody.GetProperty("skipped").GetInt32());

        var questions = await client.GetFromJsonAsync<JsonElement>("/api/prep/questions");
        Assert.Equal(2, questions.GetArrayLength());
        var answered = questions.EnumerateArray()
            .Single(q => q.GetProperty("question").GetString() == "Pergunta respondida?");
        Assert.Equal("Respondida", answered.GetProperty("status").GetString());
        var attempt = Assert.Single(answered.GetProperty("attempts").EnumerateArray());
        Assert.Equal("Resposta original", attempt.GetProperty("answer").GetString());
    }

    [Fact]
    public async Task Attempt_ShouldNotTouchProfileProfileQaMatchOrAtsCache()
    {
        using var factory = new PrepFactory();
        var client = factory.CreateClient();
        await factory.SeedAsync();
        await client.PostAsync("/api/prep/import-profile-qa", null);

        var questions = await client.GetFromJsonAsync<JsonElement>("/api/prep/questions");
        var pending = questions.EnumerateArray()
            .Single(q => q.GetProperty("question").GetString() == "Pergunta pendente?");
        var questionId = pending.GetProperty("id").GetInt32();

        var response = await client.PostAsJsonAsync(
            $"/api/prep/questions/{questionId}/attempts",
            new { answer = "Minha tentativa de prática" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Respondida", body.GetProperty("status").GetString());

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CareerPilotDbContext>();
        var profile = await db.UserProfiles.SingleAsync();
        Assert.Equal("Currículo base", profile.RawText);
        var qa = await db.ProfileQAs.SingleAsync(q => q.Question == "Pergunta pendente?");
        Assert.Null(qa.Answer);
        var job = await db.JobOffers.SingleAsync();
        Assert.Equal(87m, job.FitScore);
        Assert.Equal("fingerprint-original", job.AtsResumeFingerprint);
    }

    [Fact]
    public async Task CreateQuestion_Empty_ShouldReturn400_AndArchiveValidatesStatus()
    {
        using var factory = new PrepFactory();
        var client = factory.CreateClient();
        await factory.SeedAsync();

        var empty = await client.PostAsJsonAsync("/api/prep/questions", new { question = "  " });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);

        var created = await client.PostAsJsonAsync(
            "/api/prep/questions", new { question = "Como você lida com conflito?", topic = "comportamento" });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var invalid = await client.PatchAsJsonAsync(
            $"/api/prep/questions/{id}", new { status = "Qualquer" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var archived = await client.PatchAsJsonAsync(
            $"/api/prep/questions/{id}", new { status = "Arquivada" });
        Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
    }

    [Fact]
    public async Task EvaluateAttempt_ShouldClampScoresAndMatchGoldenRubric()
    {
        using var factory = new PrepFactory();
        var client = factory.CreateClient();
        await factory.SeedAsync();
        await client.PostAsync("/api/prep/import-profile-qa", null);

        var questions = await client.GetFromJsonAsync<JsonElement>("/api/prep/questions");
        var answered = questions.EnumerateArray()
            .Single(q => q.GetProperty("question").GetString() == "Pergunta respondida?");
        var attemptId = answered.GetProperty("attempts")[0].GetProperty("id").GetInt32();

        var response = await client.PostAsync($"/api/prep/attempts/{attemptId}/evaluate", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var attempt = body.GetProperty("attempts")[0];
        var evaluation = JsonDocument.Parse(
            attempt.GetProperty("evaluationJson").GetString()!).RootElement;

        // Nota 9 do stub é limitada a 5; estrutura bate com o golden.
        Assert.Equal(5m, evaluation.GetProperty("dimensoes")
            .GetProperty("fundamentacao").GetProperty("nota").GetDecimal());
        Assert.Equal("Afirmação sem lastro",
            evaluation.GetProperty("verificar")[0].GetString());
        var golden = JsonDocument.Parse(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "Golden", "prep-evaluation.json"))).RootElement;
        Assert.Equal(
            golden.EnumerateObject().Select(p => p.Name).OrderBy(n => n),
            evaluation.EnumerateObject().Select(p => p.Name).OrderBy(n => n));
        Assert.Equal(
            golden.GetProperty("dimensoes").EnumerateObject().Select(p => p.Name).OrderBy(n => n),
            evaluation.GetProperty("dimensoes").EnumerateObject().Select(p => p.Name).OrderBy(n => n));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CareerPilotDbContext>();
        var log = await db.AiExecutionLogs.SingleAsync(l => l.Operation == "PrepEvaluation");
        Assert.True(log.Success);
    }


    [Fact]
    public async Task Promotion_ApproveWritesOnceToActiveProfile_RejectWritesNothing()
    {
        using var factory = new PrepFactory();
        var client = factory.CreateClient();
        await factory.SeedAsync();
        await client.PostAsync("/api/prep/import-profile-qa", null);

        var questions = await client.GetFromJsonAsync<JsonElement>("/api/prep/questions");
        var attemptId = questions.EnumerateArray()
            .Single(q => q.GetProperty("question").GetString() == "Pergunta respondida?")
            .GetProperty("attempts")[0].GetProperty("id").GetInt32();

        // Propor não escreve fora do módulo.
        var proposed = await client.PostAsJsonAsync(
            $"/api/prep/attempts/{attemptId}/promote",
            new { proposedText = "Fato revisado para o perfil" });
        Assert.Equal(HttpStatusCode.OK, proposed.StatusCode);
        var promotionId = (await proposed.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CareerPilotDbContext>();
            Assert.Equal(2, await db.ProfileQAs.CountAsync());
        }

        // Aprovar cria exatamente uma ProfileQA respondida no perfil ativo.
        var approved = await client.PostAsync($"/api/prep/promotions/{promotionId}/approve", null);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        var approvedBody = await approved.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Aprovada", approvedBody.GetProperty("status").GetString());
        Assert.True(approvedBody.GetProperty("appliedProfileQaId").GetInt32() > 0);

        // Aprovar de novo é recusado e não duplica.
        var again = await client.PostAsync($"/api/prep/promotions/{promotionId}/approve", null);
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CareerPilotDbContext>();
            var promoted = await db.ProfileQAs
                .SingleAsync(q => q.Category == "prep-promotion");
            Assert.Equal("Fato revisado para o perfil", promoted.Answer);
            Assert.NotNull(promoted.AnsweredAt);
            Assert.Equal(3, await db.ProfileQAs.CountAsync());
        }

        // Recusar outra proposta não escreve nada.
        var second = await client.PostAsJsonAsync(
            $"/api/prep/attempts/{attemptId}/promote",
            new { proposedText = "Texto que não entra" });
        var secondId = (await second.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
        var rejected = await client.PostAsync($"/api/prep/promotions/{secondId}/reject", null);
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CareerPilotDbContext>();
            Assert.Equal(3, await db.ProfileQAs.CountAsync());
        }
    }


    [Fact]
    public async Task Promotion_WithMilestone_CreatesLearningOnlyOnApprove()
    {
        using var factory = new PrepFactory();
        var client = factory.CreateClient();
        await factory.SeedAsync();
        await client.PostAsync("/api/prep/import-profile-qa", null);

        var questions = await client.GetFromJsonAsync<JsonElement>("/api/prep/questions");
        var attemptId = questions.EnumerateArray()
            .Single(q => q.GetProperty("question").GetString() == "Pergunta respondida?")
            .GetProperty("attempts")[0].GetProperty("id").GetInt32();

        var proposed = await client.PostAsJsonAsync(
            $"/api/prep/attempts/{attemptId}/promote",
            new
            {
                proposedText = "Pratiquei testes com xUnit e Playwright",
                alsoSaveAsMilestone = true,
                milestoneTitle = "Testes automatizados",
                milestoneTags = "xUnit, Playwright"
            });
        Assert.Equal(HttpStatusCode.OK, proposed.StatusCode);
        var promotionId = (await proposed.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        // Propor nao cria aprendizado; so a aprovacao cria, uma unica vez.
        var before = await client.GetFromJsonAsync<JsonElement>("/api/milestones");
        Assert.Equal(0, before.GetArrayLength());

        var approved = await client.PostAsync($"/api/prep/promotions/{promotionId}/approve", null);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        var body = await approved.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("appliedMilestoneId").GetInt32() > 0);

        var after = await client.GetFromJsonAsync<JsonElement>("/api/milestones");
        var milestone = Assert.Single(after.EnumerateArray());
        Assert.Equal("Testes automatizados", milestone.GetProperty("title").GetString());
        Assert.Equal("xUnit, Playwright", milestone.GetProperty("tags").GetString());
    }


    [Fact]
    public async Task GenerateFromJob_ShouldCreateMockQuestionsWithoutTouchingProfileQa()
    {
        using var factory = new PrepFactory();
        var client = factory.CreateClient();
        await factory.SeedAsync();

        int jobId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CareerPilotDbContext>();
            jobId = (await db.JobOffers.SingleAsync()).Id;
        }

        var response = await client.PostAsync($"/api/prep/questions/from-job/{jobId}", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, created.GetArrayLength());
        Assert.All(created.EnumerateArray(), q =>
        {
            Assert.Equal("job-gap", q.GetProperty("source").GetString());
            Assert.Equal(jobId, q.GetProperty("jobOfferId").GetInt32());
        });

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<CareerPilotDbContext>();
        Assert.Equal(2, await verifyDb.ProfileQAs.CountAsync());
        var log = await verifyDb.AiExecutionLogs
            .SingleAsync(l => l.Operation == "PrepQuestionsFromJob");
        Assert.True(log.Success);
    }

    private sealed class RubricStubChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var systemText = string.Join(" ", messages.Select(m => m.Text));
            if (systemText.Contains("simulado"))
            {
                const string perguntas = """
                    { "perguntas": [
                      { "question": "Como você usaria Kafka em produção?", "gap": "Kafka" },
                      { "question": "Como você deployaria no Kubernetes?", "gap": "Kubernetes" },
                      { "question": "Que experiência adjacente você tem com mensageria?", "gap": "Kafka" }
                    ] }
                    """;
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, perguntas))
                {
                    ModelId = "stub-perguntas",
                    Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 50, TotalTokenCount = 150 }
                });
            }

            const string json = """
                {
                  "dimensoes": {
                    "fundamentacao": { "nota": 9, "justificativa": "Apoiado no currículo" },
                    "estrutura": { "nota": 4, "justificativa": "Contexto, ação e resultado" },
                    "especificidade": { "nota": 4, "justificativa": "Números concretos" },
                    "concisao": { "nota": 3, "justificativa": "Poderia encurtar" }
                  },
                  "pontos_fortes": ["Resultado quantificado"],
                  "melhorias": ["Explicitar a decisão técnica"],
                  "verificar": ["Afirmação sem lastro"],
                  "roteiro_sugerido": ["Contexto", "Ação", "Resultado"]
                }
                """;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json))
            {
                ModelId = "stub-rubric",
                Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 50, TotalTokenCount = 150 }
            });
        }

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
}
