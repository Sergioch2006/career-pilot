using System.Runtime.CompilerServices;
using System.Text.Json;
using CareerPilot.Api.Models;
using CareerPilot.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Xunit;

namespace CareerPilot.Evals;

/// <summary>
/// Carta de apresentação por vaga (spec 002): chat client fake no padrão
/// existente (StubAtsChatClient), sem IA real. Guardas determinísticas,
/// idioma da vaga, persistência por merge e telemetria CoverLetter.
/// </summary>
public class CoverLetterTests
{
    private sealed class CapturingChatClient(string json) : IChatClient
    {
        public string? SystemPrompt { get; private set; }
        public string? UserPrompt { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var list = messages.ToList();
            SystemPrompt = list.FirstOrDefault(m => m.Role == ChatRole.System)?.Text;
            UserPrompt = list.FirstOrDefault(m => m.Role == ChatRole.User)?.Text;
            return Task.FromResult(
                new ChatResponse(new ChatMessage(ChatRole.Assistant, json)));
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

    private static async Task<(TestDb TestDb, JobOffer Job)> SeedAsync(
        string jobTitle,
        string jobDescription,
        string? requirementsJson = null,
        string? fitAnalysisJson = null)
    {
        var testDb = await TestDb.CreateAsync();
        var db = testDb.Db;
        var profile = new UserProfile
        {
            FullName = "Alex Example",
            Email = "alex@example.com",
            SourceType = "json",
            IsActive = true,
            RawText = "# Alex Example\n\nEngenheiro de Software Full Stack Senior\n" +
                      "C# e React em producao, APIs ASP.NET Core, SQL Server. " +
                      "Integracao com SAP HANA. Ingles avancado, comunicacao " +
                      "diaria em ingles com equipes internacionais."
        };
        db.UserProfiles.Add(profile);
        await db.SaveChangesAsync();

        var job = new JobOffer
        {
            Title = jobTitle,
            Company = "Acme",
            Description = jobDescription,
            UserProfileId = profile.Id,
            RequirementsJson = requirementsJson,
            FitAnalysisJson = fitAnalysisJson
        };
        db.JobOffers.Add(job);
        await db.SaveChangesAsync();
        return (testDb, job);
    }

    [Fact]
    public async Task GenerateAsync_AdvancedEnglishJob_ShouldApplyGuardsAndPersist()
    {
        var (testDb, job) = await SeedAsync(
            "Pessoa Desenvolvedora .NET Senior",
            "Atuar com C# e React em equipe remota. Ingles avancado para " +
            "comunicacao com clientes internacionais.",
            requirementsJson: """{"stack":["C#","React","AKS","SAP S/4HANA"]}""",
            fitAnalysisJson: """{"resposta_recrutador":"Ola, tenho interesse na vaga.","match_score":88}""");
        await using var _ = testDb;

        // Modelo desobedece: afirma fluência, copia AKS da vaga e troca
        // SAP HANA (evidenciado) por SAP S/4HANA (sem evidência).
        var chatClient = new CapturingChatClient("""
            {"carta_apresentacao":"Dear Hiring Team,\n\nI build production APIs with C# and React, and I have Fluent English for daily communication. I operate AKS clusters in production. I integrated systems with SAP S/4HANA.\n\nBest regards,\nAlex Example"}
            """);
        var service = new CoverLetterService(testDb.Db, chatClient);

        var result = await service.GenerateAsync(job.Id);

        Assert.Equal("en", result.Language);
        Assert.Contains("ENGLISH", chatClient.SystemPrompt);
        Assert.Contains("Advanced English", result.CoverLetter);
        Assert.DoesNotContain("Fluent English", result.CoverLetter);
        Assert.DoesNotContain("AKS", result.CoverLetter);
        Assert.Contains("SAP HANA", result.CoverLetter);
        Assert.DoesNotContain("S/4HANA", result.CoverLetter);
        Assert.Contains("AKS", result.RemovedUnevidencedTerms);
        Assert.Contains("SAP S/4HANA", result.RemovedUnevidencedTerms);

        var saved = await testDb.Db.JobOffers.AsNoTracking()
            .SingleAsync(j => j.Id == job.Id);
        using var analysis = JsonDocument.Parse(saved.FitAnalysisJson!);
        Assert.Equal(result.CoverLetter,
            analysis.RootElement.GetProperty("carta_apresentacao").GetString());
        // Merge preserva resposta ao recrutador e o resto da análise.
        Assert.Equal("Ola, tenho interesse na vaga.",
            analysis.RootElement.GetProperty("resposta_recrutador").GetString());
        Assert.Equal(88,
            analysis.RootElement.GetProperty("match_score").GetInt32());

        var log = await testDb.Db.AiExecutionLogs.AsNoTracking().SingleAsync();
        Assert.Equal("CoverLetter", log.Operation);
        Assert.True(log.Success);
        Assert.Equal(job.Id, log.JobOfferId);
    }

    [Fact]
    public async Task GenerateAsync_PortugueseJob_ShouldGeneratePortugueseLetter()
    {
        var (testDb, job) = await SeedAsync(
            "Pessoa Desenvolvedora .NET Senior",
            "Atuar no desenvolvimento de aplicacoes web com C# e React " +
            "em equipe remota, com requisitos de experiencia em APIs.",
            requirementsJson: """{"stack":["C#","React"]}""");
        await using var _ = testDb;

        var chatClient = new CapturingChatClient("""
            {"carta_apresentacao":"Prezada equipe,\n\nDesenvolvo APIs em producao com C# e React.\n\nAtenciosamente,\nAlex Example"}
            """);
        var service = new CoverLetterService(testDb.Db, chatClient);

        var result = await service.GenerateAsync(job.Id);

        Assert.Equal("pt", result.Language);
        Assert.Contains("PORTUGUESE", chatClient.SystemPrompt);
        Assert.Empty(result.RemovedUnevidencedTerms);
        Assert.Contains("Prezada equipe", result.CoverLetter);
    }

    [Fact]
    public async Task GenerateAsync_UnknownJob_ShouldThrowKeyNotFound()
    {
        await using var testDb = await TestDb.CreateAsync();
        var service = new CoverLetterService(
            testDb.Db, new CapturingChatClient("{}"));

        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => service.GenerateAsync(999));
        Assert.Empty(await testDb.Db.AiExecutionLogs.ToListAsync());
    }

    [Fact]
    public async Task GenerateAsync_WithoutProfile_ShouldThrowInvalidOperation()
    {
        await using var testDb = await TestDb.CreateAsync();
        var job = new JobOffer
        {
            Title = "Dev .NET",
            Company = "Acme",
            Description = "Vaga remota C#"
        };
        testDb.Db.JobOffers.Add(job);
        await testDb.Db.SaveChangesAsync();
        var service = new CoverLetterService(
            testDb.Db, new CapturingChatClient("{}"));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.GenerateAsync(job.Id));
    }

    [Fact]
    public void Guard_FluentRequiredJob_ShouldKeepFluentEnglish()
    {
        var (letter, removed) = CoverLetterGuard.Apply(
            "I have Fluent English and build APIs with C#.",
            """{"stack":["C#"]}""",
            "C# em producao, comunicacao diaria em ingles.",
            requiresFluentEnglish: true);

        Assert.Contains("Fluent English", letter);
        Assert.Empty(removed);
    }

    [Fact]
    public void Guard_EvidencedSkill_ShouldNotBeRemoved()
    {
        var (letter, removed) = CoverLetterGuard.Apply(
            "I run Kafka in production. I also build APIs with C#.",
            """{"stack":["Kafka","C#"]}""",
            "Kafka e C# em producao.",
            requiresFluentEnglish: false);

        Assert.Contains("Kafka", letter);
        Assert.Empty(removed);
    }
}
