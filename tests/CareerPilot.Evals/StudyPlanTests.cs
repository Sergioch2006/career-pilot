using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CareerPilot.Api.Data;
using CareerPilot.Api.Models;
using CareerPilot.Api.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CareerPilot.Evals;

/// <summary>
/// Plano de Estudos na Preparação: seed idempotente por slug (preserva o
/// status do usuário), validação de status e progresso das perguntas
/// vinculadas por PrepQuestion.Topic. Como o resto da Preparação, nada
/// aqui escreve no perfil.
/// </summary>
public class StudyPlanTests
{
    private sealed class StudyPlanFactory : WebApplicationFactory<Program>
    {
        private readonly string _dbPath =
            Path.Combine(Path.GetTempPath(), $"careerpilot-studyplan-{Guid.NewGuid():N}.db");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                var descriptor = services.SingleOrDefault(
                    d => d.ServiceType == typeof(DbContextOptions<CareerPilotDbContext>));
                if (descriptor is not null) services.Remove(descriptor);
                services.AddDbContext<CareerPilotDbContext>(options =>
                    options.UseSqlite($"Data Source={_dbPath}"));
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(_dbPath)) File.Delete(_dbPath);
        }
    }

    [Fact]
    public async Task Seed_ShouldBeIdempotentAndPreserveEditedStatus()
    {
        await using var testDb = await TestDb.CreateAsync();
        var db = testDb.Db;

        await StudyPlanSeed.EnsureSeededAsync(db);
        var firstCount = await db.StudyTopics.CountAsync();
        var firstResources = await db.StudyResources.CountAsync();
        Assert.Equal(StudyPlanSeed.CatalogSlugs.Count, firstCount);
        Assert.True(firstResources > 0);

        // o usuário edita um status; o re-seed não pode sobrescrever nem duplicar.
        var kafka = await db.StudyTopics.SingleAsync(t => t.Slug == "kafka");
        kafka.Status = StudyTopicStatuses.Estudando;
        await db.SaveChangesAsync();

        await StudyPlanSeed.EnsureSeededAsync(db);
        await StudyPlanSeed.EnsureSeededAsync(db);

        Assert.Equal(firstCount, await db.StudyTopics.CountAsync());
        Assert.Equal(firstResources, await db.StudyResources.CountAsync());
        var slugs = await db.StudyTopics.Select(t => t.Slug).ToListAsync();
        Assert.Equal(slugs.Count, slugs.Distinct().Count());
        var kafkaAfter = await db.StudyTopics.AsNoTracking().SingleAsync(t => t.Slug == "kafka");
        Assert.Equal(StudyTopicStatuses.Estudando, kafkaAfter.Status);

        // Trilha Claude Academy já está em andamento (cursos concluídos).
        var academy = await db.StudyTopics.AsNoTracking()
            .SingleAsync(t => t.Slug == "claude-academy");
        Assert.Equal(StudyTopicStatuses.Estudando, academy.Status);
    }

    [Fact]
    public async Task GetStudyPlan_ShouldSeedTopicsWithLinksAndProgressCounts()
    {
        using var factory = new StudyPlanFactory();
        var client = factory.CreateClient();

        // Perguntas vinculadas: 3 de kubernetes (2 respondidas, 1 avaliada,
        // 1 arquivada fora da conta) e 1 de outro tópico.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CareerPilotDbContext>();
            var evaluated = new PrepQuestion
            {
                Question = "Como funciona um probe de readiness?",
                Topic = "kubernetes",
                Status = "Respondida",
            };
            evaluated.Attempts.Add(new PrepAttempt
            {
                Answer = "Resposta avaliada.",
                EvaluationJson = "{}",
                EvaluatedAt = DateTime.UtcNow,
            });
            var answered = new PrepQuestion
            {
                Question = "Deployment x StatefulSet?",
                Topic = "Kubernetes",
                Status = "Respondida",
            };
            answered.Attempts.Add(new PrepAttempt { Answer = "Resposta sem avaliacao." });
            db.PrepQuestions.AddRange(
                evaluated,
                answered,
                new PrepQuestion { Question = "O que e um Service?", Topic = "kubernetes" },
                new PrepQuestion
                {
                    Question = "Pergunta arquivada?",
                    Topic = "kubernetes",
                    Status = "Arquivada",
                },
                new PrepQuestion { Question = "Partições?", Topic = "kafka" });
            await db.SaveChangesAsync();
        }

        var topics = await client.GetFromJsonAsync<JsonElement>("/api/prep/study-plan");
        Assert.Equal(StudyPlanSeed.CatalogSlugs.Count, topics.GetArrayLength());

        var kubernetes = topics.EnumerateArray()
            .Single(t => t.GetProperty("slug").GetString() == "kubernetes");
        Assert.Equal(3, kubernetes.GetProperty("questionsTotal").GetInt32());
        Assert.Equal(2, kubernetes.GetProperty("questionsAnswered").GetInt32());
        Assert.Equal(1, kubernetes.GetProperty("questionsEvaluated").GetInt32());
        Assert.Equal(67, kubernetes.GetProperty("progressPercent").GetInt32());
        var urls = kubernetes.GetProperty("resources").EnumerateArray()
            .Select(r => r.GetProperty("url").GetString())
            .ToList();
        Assert.Contains("https://www.youtube.com/watch?v=IeB9_PSGp6k", urls);
        Assert.Contains("https://www.youtube.com/watch?v=oxWEVQP5_Rg", urls);

        var kafka = topics.EnumerateArray()
            .Single(t => t.GetProperty("slug").GetString() == "kafka");
        Assert.Equal(1, kafka.GetProperty("questionsTotal").GetInt32());
        Assert.Equal(0, kafka.GetProperty("progressPercent").GetInt32());
    }

    [Fact]
    public async Task PatchStudyTopicStatus_ShouldValidateAndPersist()
    {
        using var factory = new StudyPlanFactory();
        var client = factory.CreateClient();

        var topics = await client.GetFromJsonAsync<JsonElement>("/api/prep/study-plan");
        var blazor = topics.EnumerateArray()
            .Single(t => t.GetProperty("slug").GetString() == "blazor");
        var id = blazor.GetProperty("id").GetInt32();
        Assert.Equal(StudyTopicStatuses.NaoIniciado, blazor.GetProperty("status").GetString());

        var invalid = await client.PatchAsJsonAsync(
            $"/api/prep/study-plan/{id}", new { status = "Dominado" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var unknown = await client.PatchAsJsonAsync(
            "/api/prep/study-plan/9999", new { status = StudyTopicStatuses.Estudando });
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        var ok = await client.PatchAsJsonAsync(
            $"/api/prep/study-plan/{id}", new { status = StudyTopicStatuses.Atestado });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var body = await ok.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(StudyTopicStatuses.Atestado, body.GetProperty("status").GetString());

        var after = await client.GetFromJsonAsync<JsonElement>("/api/prep/study-plan");
        var blazorAfter = after.EnumerateArray()
            .Single(t => t.GetProperty("slug").GetString() == "blazor");
        Assert.Equal(StudyTopicStatuses.Atestado, blazorAfter.GetProperty("status").GetString());

        // Mudar status de estudo nunca escreve no perfil.
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CareerPilotDbContext>();
        Assert.Equal(0, await db.UserProfiles.CountAsync());
        Assert.Equal(0, await db.ProfileQAs.CountAsync());
    }
}
