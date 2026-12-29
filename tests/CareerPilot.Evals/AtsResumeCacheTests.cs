using System.Runtime.CompilerServices;
using CareerPilot.Api.Data;
using CareerPilot.Api.Models;
using CareerPilot.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace CareerPilot.Evals;

/// <summary>
/// Preview, PDF e DOCX do ATS reaproveitam o payload já gerado: só a
/// primeira geração chama o LLM (e grava telemetria).
/// </summary>
public class AtsResumeCacheTests
{
    [Fact]
    public async Task GenerateCustomAsync_ShouldReuseCachedPayloadAcrossFormats()
    {
        await using var testDb = await TestDb.CreateAsync();
        var dbContext = testDb.Db;

        dbContext.UserProfiles.Add(new UserProfile
        {
            FullName = "Alex Example",
            Email = "alex@example.com",
            SourceType = "json",
            RawText = "Senior .NET engineer with C# and React experience."
        });
        var job = new JobOffer
        {
            Title = "Senior .NET Developer",
            Company = "Acme",
            Description = "Remote role requiring C# and ASP.NET Core."
        };
        dbContext.JobOffers.Add(job);
        await dbContext.SaveChangesAsync();

        var chatClient = new CountingAtsChatClient();
        var service = new AtsResumeService(dbContext, chatClient, new StubHostEnvironment());

        var preview = await service.GenerateCustomAsync(job.Id, null, "preview");
        var previewAgain = await service.GenerateCustomAsync(job.Id, null, "preview");
        var docx = await service.GenerateCustomAsync(job.Id, null, "docx");

        Assert.False(preview.FromCache);
        Assert.True(previewAgain.FromCache);
        Assert.True(docx.FromCache);
        Assert.Equal(1, chatClient.CallCount);
        Assert.Equal(preview.Html, previewAgain.Html);

        var logs = await dbContext.AiExecutionLogs.ToListAsync();
        Assert.Single(logs);
        Assert.Equal("AtsResumePreview", logs[0].Operation);
        Assert.Equal(job.Id, logs[0].JobOfferId);

        var forced = await service.GenerateCustomAsync(job.Id, null, "preview", forceRegenerate: true);
        Assert.False(forced.FromCache);
        Assert.Equal(2, chatClient.CallCount);
        Assert.Equal(2, await dbContext.AiExecutionLogs.CountAsync());
    }


    [Fact]
    public async Task GenerateCustomAsync_ShouldNotUseJobTitleAsProfessionalTitle()
    {
        await using var testDb = await TestDb.CreateAsync();
        var dbContext = testDb.Db;

        dbContext.UserProfiles.Add(new UserProfile
        {
            FullName = "Alex Example",
            Email = "alex@example.com",
            SourceType = "json",
            RawText = "# Alex Example\n\nEngenheiro de Software Full Stack Sênior | C# / .NET | Angular | React\n\nCidade, UF | alex@example.com"
        });
        var job = new JobOffer
        {
            Title = "Pessoa Desenvolvedora .NET e React Sênior",
            Company = "Acme",
            Description = "Vaga remota .NET e React."
        };
        dbContext.JobOffers.Add(job);
        await dbContext.SaveChangesAsync();

        // LLM copiou o cargo da vaga para target_title: a guarda corrige
        // para o titulo profissional da headline do curriculo base.
        var chatClient = new CountingAtsChatClient("Pessoa Desenvolvedora .NET e React Sênior");
        var service = new AtsResumeService(dbContext, chatClient, new StubHostEnvironment());

        var preview = await service.GenerateCustomAsync(job.Id, null, "preview");

        Assert.Contains("Engenheiro de Software Full Stack", preview.Html);
        Assert.DoesNotContain("Pessoa Desenvolvedora .NET e React", preview.Html);
        Assert.DoesNotContain("PROJETOS RELEVANTES", preview.Html);
        Assert.DoesNotContain("CareerPilot", preview.Html);
    }

    private sealed class CountingAtsChatClient(string targetTitle = "Senior .NET Developer") : IChatClient
    {
        public int CallCount { get; private set; }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            var json = $$"""
                {
                  "language": "en",
                  "full_name": "Alex Example",
                  "target_title": "{{targetTitle}}",
                  "contact_line": "alex@example.com",
                  "summary": "Senior engineer.",
                  "skills": ["C#", "ASP.NET Core"],
                  "experiences": [{ "role": "Senior .NET Developer", "company": "Acme", "period": "2020 - 2025", "bullets": ["Built APIs with C# and ASP.NET Core."] }],
                  "projects": [{ "name": "CareerPilot", "description": "Projeto pessoal" }],
                  "education": [],
                  "languages": ["Portuguese", "English"]
                }
                """;
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json))
            {
                Usage = new UsageDetails
                {
                    InputTokenCount = 300,
                    OutputTokenCount = 200,
                    TotalTokenCount = 500
                }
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

    private sealed class StubHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "CareerPilot.Tests";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
