using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using CareerPilot.Api.Models;
using CareerPilot.Api.Options;
using CareerPilot.Api.Services;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace CareerPilot.Evals;

/// <summary>
/// Regra de idioma do ATS (2026-12-29, correção 15:08): vaga em
/// inglês ou exigindo inglês fluente ou avançado gera currículo em
/// inglês; senão, em português. O usuário tem inglês avançado.
/// Decisão determinística, sem LLM — o modelo não escolhe o idioma.
/// </summary>
public class AtsLanguageTests
{
    [Fact]
    public void Detect_PortugueseJobRequiringFluentEnglish_ShouldBeEnglish()
    {
        // Caso AMcom: título e descrição em português, inglês fluente
        // exigido — o ATS tem que sair em inglês.
        var language = AtsLanguageDetector.Detect(
            "Pessoa Desenvolvedora .NET e React Sênior com Inglês Fluente",
            "RESPONSABILIDADES: Atuar no desenvolvimento e evolução de aplicações web. " +
            "Inglês fluente, com capacidade de comunicação verbal em reuniões técnicas.");

        Assert.Equal("en", language);
    }

    [Fact]
    public void Detect_PurePortugueseJob_ShouldBePortuguese()
    {
        var language = AtsLanguageDetector.Detect(
            "Pessoa desenvolvedora Fullstack Sênior",
            "Buscamos pessoa desenvolvedora com experiência em C# e React para atuar " +
            "no desenvolvimento de sistemas, com conhecimento de microsserviços e " +
            "responsabilidades de evolução da plataforma em equipe remota.");

        Assert.Equal("pt", language);
    }

    [Fact]
    public void Detect_EnglishDescription_ShouldBeEnglish()
    {
        var language = AtsLanguageDetector.Detect(
            "Senior Full Stack Developer",
            "We are looking for a senior engineer with strong experience building " +
            "web applications. You will work with our team and own the development " +
            "of services, with requirements including knowledge of cloud platforms.");

        Assert.Equal("en", language);
    }

    [Fact]
    public void Detect_FluentEnglishRequirementInEnglish_ShouldBeEnglish()
    {
        Assert.Equal("en", AtsLanguageDetector.Detect(
            "Desenvolvedor .NET Sênior",
            "Vaga remota para desenvolvimento de sistemas. Fluent English is required " +
            "for daily communication with the team."));
        Assert.True(AtsLanguageDetector.RequiresFluentEnglish("fluência em inglês"));
        Assert.True(AtsLanguageDetector.RequiresFluentEnglish("English fluency required"));
        Assert.True(AtsLanguageDetector.RequiresFluentEnglish("fluency in English"));
        Assert.True(AtsLanguageDetector.RequiresFluentEnglish("fluent in English"));
    }

    [Fact]
    public void Detect_AdvancedEnglishAlone_ShouldBeEnglish()
    {
        // Correção do usuário (2026-12-29 15:08): ele tem inglês
        // avançado, então exigência de inglês avançado também gera
        // ATS em inglês — mesmo com a vaga escrita em português.
        var language = AtsLanguageDetector.Detect(
            "Pessoa Desenvolvedora .NET Sênior",
            "Buscamos pessoa desenvolvedora com experiência em C# para atuar no " +
            "desenvolvimento de sistemas em equipe remota. Inglês avançado para " +
            "comunicação com clientes e times internacionais.");

        Assert.Equal("en", language);
        Assert.True(AtsLanguageDetector.RequiresAdvancedEnglish("inglês avançado"));
        Assert.False(AtsLanguageDetector.RequiresFluentEnglish("inglês avançado"));
        Assert.True(AtsLanguageDetector.RequiresEnglishProficiency("inglês avançado"));
        // Avançado a fluente menciona os dois níveis.
        Assert.True(AtsLanguageDetector.RequiresFluentEnglish("inglês avançado a fluente"));
        Assert.True(AtsLanguageDetector.RequiresAdvancedEnglish("inglês avançado a fluente"));
    }

    [Fact]
    public void Detect_AdvancedEnglishVariants_ShouldBeEnglish()
    {
        // Caso BairesDev: descrição/requisitos com "advanced proficiency
        // in English" / "Inglês avançado".
        Assert.Equal("en", AtsLanguageDetector.Detect(
            "C# Developer - Remote Work",
            "Vaga remota para desenvolvimento de sistemas em equipe internacional. " +
            "Requirements include advanced proficiency in English."));
        Assert.True(AtsLanguageDetector.RequiresAdvancedEnglish("advanced English"));
        Assert.True(AtsLanguageDetector.RequiresAdvancedEnglish("advanced proficiency in English"));
        Assert.True(AtsLanguageDetector.RequiresAdvancedEnglish("nível avançado de inglês"));
        Assert.True(AtsLanguageDetector.RequiresAdvancedEnglish("inglês em nível avançado"));
        Assert.True(AtsLanguageDetector.RequiresAdvancedEnglish("English at an advanced level"));
        Assert.True(AtsLanguageDetector.RequiresAdvancedEnglish(
            "{ \"obrigatorios\": [\"Inglês avançado (comunicação com clientes)\"] }"));
    }

    [Fact]
    public void Detect_IntermediateEnglishAlone_ShouldStayPortuguese()
    {
        var language = AtsLanguageDetector.Detect(
            "Pessoa Desenvolvedora .NET Sênior",
            "Buscamos pessoa desenvolvedora com experiência em C# para atuar no " +
            "desenvolvimento de sistemas em equipe remota, com responsabilidades " +
            "de evolução da plataforma. Inglês intermediário para leitura de " +
            "documentação técnica.");

        Assert.Equal("pt", language);
        Assert.False(AtsLanguageDetector.RequiresEnglishProficiency("inglês intermediário"));
        Assert.False(AtsLanguageDetector.RequiresEnglishProficiency("inglês básico"));
    }

    [Fact]
    public void Detect_OtherLanguageFluent_ShouldNotTrigger()
    {
        Assert.False(AtsLanguageDetector.RequiresFluentEnglish(
            "inglês intermediário, espanhol fluente"));
        Assert.False(AtsLanguageDetector.RequiresAdvancedEnglish(
            "inglês intermediário, espanhol avançado"));
        Assert.False(AtsLanguageDetector.RequiresAdvancedEnglish(
            "advanced Spanish and English basics"));
    }

    [Fact]
    public void Coverage_FluentEnglishCountsForInglesFluente_AndViceVersa()
    {
        var englishResume = AtsCoverageCalculator.Calculate(
            """{ "stack": ["C#", "Inglês fluente"] }""",
            """{ "skills": ["C#", "Fluent English"], "experiences": [] }""",
            profileQaSelected: 0,
            profileQaTotal: 0);
        Assert.Equal(2, englishResume.KeywordsPresent);
        Assert.Empty(englishResume.MissingKeywords);

        var portugueseResume = AtsCoverageCalculator.Calculate(
            """{ "stack": ["C#", "Fluent English"] }""",
            """{ "skills": ["C#", "Inglês fluente"], "experiences": [] }""",
            profileQaSelected: 0,
            profileQaTotal: 0);
        Assert.Equal(2, portugueseResume.KeywordsPresent);
        Assert.Empty(portugueseResume.MissingKeywords);
    }

    [Fact]
    public void Coverage_AdvancedEnglishCountsForInglesAvancado_AndViceVersa()
    {
        var englishResume = AtsCoverageCalculator.Calculate(
            """{ "stack": ["C#", "Inglês avançado"] }""",
            """{ "skills": ["C#", "Advanced English"], "experiences": [] }""",
            profileQaSelected: 0,
            profileQaTotal: 0);
        Assert.Equal(2, englishResume.KeywordsPresent);
        Assert.Empty(englishResume.MissingKeywords);

        var portugueseResume = AtsCoverageCalculator.Calculate(
            """{ "stack": ["C#", "Advanced English"] }""",
            """{ "skills": ["C#", "Inglês avançado"], "experiences": [] }""",
            profileQaSelected: 0,
            profileQaTotal: 0);
        Assert.Equal(2, portugueseResume.KeywordsPresent);
        Assert.Empty(portugueseResume.MissingKeywords);
    }

    [Fact]
    public void Coverage_PortuguesePhrasePresentInEnglish_ShouldNotFlagMissing()
    {
        // Caso real AMcom: stack em português, ATS em inglês dizendo
        // "AI-powered development tools (GitHub Copilot, Claude, ChatGPT)".
        var report = AtsCoverageCalculator.Calculate(
            """{ "stack": ["Ferramentas de IA (GitHub Copilot, Claude, ChatGPT)"] }""",
            """{ "skills": ["C#"], "summary": "Hands-on use of AI-powered development tools (GitHub Copilot, Claude, ChatGPT).", "experiences": [] }""",
            profileQaSelected: 0,
            profileQaTotal: 0);

        Assert.Equal(1, report.KeywordsPresent);
        Assert.Empty(report.MissingKeywords);
    }

    [Fact]
    public void EnsureStackKeywords_ShouldNotInjectPortuguesePhraseIntoEnglishResume()
    {
        var payload = JsonNode.Parse(
            """{ "language": "en", "skills": ["C#"], "summary": "AI-powered development tools (GitHub Copilot, Claude, ChatGPT)", "experiences": [] }""");
        var injected = AtsKeywordEnforcer.EnsureStackKeywords(
            payload,
            """{ "stack": ["Ferramentas de IA (GitHub Copilot, Claude, ChatGPT)"] }""",
            "Ferramentas de IA (GitHub Copilot, Claude, ChatGPT) no dia a dia",
            new AtsBudgetOptions(),
            language: "en");

        Assert.Empty(injected);
    }

    [Fact]
    public void Coverage_AccentedTermInEscapedJsonPayload_ShouldCountPresent()
    {
        // Payload serializado com encoder padrão: "Microsserviços"
        // vira "Microsservi\u00e7os" e não pode contar como ausente.
        var report = AtsCoverageCalculator.Calculate(
            """{ "stack": ["Microsserviços", "Segurança da informação"] }""",
            """{ "skills": ["Microsservi\u00e7os", "Seguran\u00e7a da informa\u00e7\u00e3o"], "experiences": [] }""",
            profileQaSelected: 0,
            profileQaTotal: 0);

        Assert.Equal(2, report.KeywordsPresent);
        Assert.Empty(report.MissingKeywords);
    }

    [Fact]
    public void EnsureStackKeywords_ShouldInjectLocalizedFormForResumeLanguage()
    {
        var payload = JsonNode.Parse(
            """{ "language": "en", "skills": ["C#"], "experiences": [] }""");
        var injected = AtsKeywordEnforcer.EnsureStackKeywords(
            payload,
            """{ "stack": ["Inglês fluente", "Microsserviços"] }""",
            "Inglês fluente e microsserviços em produção; C# sênior",
            new AtsBudgetOptions(),
            language: "en");

        Assert.Equal(["Fluent English", "Microservices"], injected);
        var skills = payload!["skills"]!.AsArray()
            .Select(s => s!.GetValue<string>()).ToArray();
        Assert.DoesNotContain("Inglês fluente", skills);
        Assert.DoesNotContain("Microsserviços", skills);
    }

    [Fact]
    public void EnsureStackKeywords_ShouldNotInjectWhenEquivalentAlreadyPresent()
    {
        var payload = JsonNode.Parse(
            """{ "language": "en", "skills": ["Fluent English"], "experiences": [] }""");
        var injected = AtsKeywordEnforcer.EnsureStackKeywords(
            payload,
            """{ "stack": ["Inglês fluente"] }""",
            "Inglês fluente em produção",
            new AtsBudgetOptions(),
            language: "en");

        Assert.Empty(injected);
    }

    [Fact]
    public void EnsureFluentEnglish_ShouldAddLocalizedPhraseOnlyWithEvidence()
    {
        var payload = JsonNode.Parse(
            """{ "language": "en", "skills": ["C#"], "languages": ["Portuguese"] }""");
        Assert.True(AtsLanguageEnforcer.EnsureFluentEnglish(
            payload, "en", "comunicação diária em inglês com equipes internacionais"));
        var languages = payload!["languages"]!.AsArray()
            .Select(s => s!.GetValue<string>()).ToArray();
        Assert.Contains("Fluent English", languages);

        // Já afirma fluência: não duplica.
        Assert.False(AtsLanguageEnforcer.EnsureFluentEnglish(
            payload, "en", "inglês fluente"));

        // Sem menção a inglês no inventário: não injeta.
        var silent = JsonNode.Parse("""{ "language": "en", "languages": [] }""");
        Assert.False(AtsLanguageEnforcer.EnsureFluentEnglish(
            silent, "en", "C# e React em produção"));
    }

    [Fact]
    public void ForceLanguage_ShouldFixLanguageFieldAndFluentPhrase()
    {
        var payload = JsonNode.Parse(
            """{ "language": "pt", "summary": "Inglês fluente em reuniões", "languages": ["Inglês fluente"] }""");
        AtsLanguageEnforcer.ForceLanguage(payload, "en");

        Assert.Equal("en", payload!["language"]!.GetValue<string>());
        Assert.Contains("Fluent English", payload["summary"]!.GetValue<string>());
        Assert.DoesNotContain("Inglês fluente", payload.ToJsonString());
    }

    [Fact]
    public void EnsureAdvancedEnglish_ShouldAddAdvancedAndDowngradeFluentClaim()
    {
        // Vaga só-avançado: modelo afirmou fluência (copiou do
        // inventário) — desce para avançado, sem invenção de nível.
        var payload = JsonNode.Parse(
            """{ "language": "en", "summary": "Senior engineer with Fluent English.", "languages": ["Portuguese", "Fluent English"] }""");
        Assert.True(AtsLanguageEnforcer.EnsureAdvancedEnglish(
            payload, "en", "comunicação diária em inglês com equipes internacionais"));
        var languages = payload!["languages"]!.AsArray()
            .Select(s => s!.GetValue<string>()).ToArray();
        Assert.Contains("Advanced English", languages);
        Assert.DoesNotContain("Fluent English", payload.ToJsonString());
        Assert.Contains("Advanced English", payload["summary"]!.GetValue<string>());

        // Já afirma avançado: não duplica nem altera.
        Assert.False(AtsLanguageEnforcer.EnsureAdvancedEnglish(
            payload, "en", "inglês avançado"));

        // Sem menção a inglês no inventário: não injeta.
        var silent = JsonNode.Parse("""{ "language": "en", "languages": [] }""");
        Assert.False(AtsLanguageEnforcer.EnsureAdvancedEnglish(
            silent, "en", "C# e React em produção"));
    }

    [Fact]
    public void ForceLanguage_ShouldTranslateAdvancedPhrase()
    {
        var payload = JsonNode.Parse(
            """{ "language": "pt", "summary": "Inglês avançado em reuniões", "languages": ["Inglês avançado"] }""");
        AtsLanguageEnforcer.ForceLanguage(payload, "en");

        Assert.Equal("en", payload!["language"]!.GetValue<string>());
        Assert.Contains("Advanced English", payload["summary"]!.GetValue<string>());
        Assert.DoesNotContain("Inglês avançado", payload.ToJsonString());
    }

    [Fact]
    public void ProfessionalTitle_ShouldLocalizeKnownTitles()
    {
        Assert.Equal("Senior Full Stack Software Engineer",
            AtsProfessionalTitle.Localize("Engenheiro de Software Full Stack Sênior", "en"));
        Assert.Equal("Engenheiro de Software Full Stack Sênior",
            AtsProfessionalTitle.Localize("Senior Full Stack Software Engineer", "pt"));
        Assert.Equal("Arquiteto de Soluções",
            AtsProfessionalTitle.Localize("Arquiteto de Soluções", "en"));
    }

    [Fact]
    public async Task GenerateCustomAsync_PortugueseJobWithFluentEnglish_ShouldForceEnglishResume()
    {
        await using var testDb = await TestDb.CreateAsync();
        var dbContext = testDb.Db;

        dbContext.UserProfiles.Add(new UserProfile
        {
            FullName = "Alex Example",
            Email = "alex@example.com",
            SourceType = "json",
            RawText = "# Alex Example\n\nEngenheiro de Software Full Stack Sênior | C# / .NET\n\n" +
                      "Comunicação diária em inglês com equipes internacionais. C# e React em produção."
        });
        var job = new JobOffer
        {
            Title = "Pessoa Desenvolvedora .NET e React Sênior com Inglês Fluente",
            Company = "Acme",
            Description = "Atuar no desenvolvimento de aplicações web com C# e React. " +
                          "Inglês fluente, com capacidade de comunicação verbal em reuniões técnicas."
        };
        dbContext.JobOffers.Add(job);
        await dbContext.SaveChangesAsync();

        // Modelo desobedece: devolve payload em português, com o cargo
        // da vaga como target_title. As guardas determinísticas corrigem
        // idioma, frase de fluência, headings e título profissional.
        var chatClient = new StubAtsChatClient("""
            {
              "language": "pt",
              "full_name": "Alex Example",
              "target_title": "Pessoa Desenvolvedora .NET e React Sênior com Inglês Fluente",
              "contact_line": "alex@example.com",
              "summary": "Engenheiro sênior com Inglês fluente.",
              "skills": ["C#", "React"],
              "experiences": [{ "role": "Desenvolvedor Sênior", "company": "Beta", "period": "2020 - 2025", "bullets": ["APIs com C# e React."] }],
              "projects": [],
              "education": [],
              "languages": ["Português", "Inglês fluente"]
            }
            """);
        var service = new AtsResumeService(dbContext, chatClient, new StubHostEnvironment());

        var preview = await service.GenerateCustomAsync(job.Id, null, "preview");

        // HtmlEncode codifica acentos (ê -> &#234;): decodifica p/ assertar.
        var html = System.Net.WebUtility.HtmlDecode(preview.Html);
        Assert.Equal("en", preview.Language);
        Assert.Contains("<html lang=\"en\">", html);
        Assert.Contains("SUMMARY", html);
        Assert.Contains("PROFESSIONAL EXPERIENCE", html);
        Assert.Contains("Fluent English", html);
        Assert.DoesNotContain("Inglês fluente", html);
        Assert.Contains("Senior Full Stack Software Engineer", html);
        Assert.DoesNotContain("Pessoa Desenvolvedora .NET e React", html);
    }

    [Fact]
    public async Task GenerateCustomAsync_PortugueseJobWithAdvancedEnglish_ShouldForceEnglishAdvancedResume()
    {
        await using var testDb = await TestDb.CreateAsync();
        var dbContext = testDb.Db;

        dbContext.UserProfiles.Add(new UserProfile
        {
            FullName = "Alex Example",
            Email = "alex@example.com",
            SourceType = "json",
            RawText = "# Alex Example\n\nEngenheiro de Software Full Stack Sênior | C# / .NET\n\n" +
                      "Inglês avançado, comunicação diária em inglês com equipes internacionais. C# e React em produção."
        });
        var job = new JobOffer
        {
            Title = "Pessoa Desenvolvedora .NET Sênior",
            Company = "Acme",
            Description = "Atuar no desenvolvimento de aplicações web com C# e React em equipe remota. " +
                          "Inglês avançado para comunicação com clientes e times internacionais."
        };
        dbContext.JobOffers.Add(job);
        await dbContext.SaveChangesAsync();

        // Modelo desobedece duas vezes: payload em português e ainda
        // afirma fluência. Guardas forçam inglês + nível avançado.
        var chatClient = new StubAtsChatClient("""
            {
              "language": "pt",
              "full_name": "Alex Example",
              "target_title": "Engenheiro de Software Full Stack Sênior",
              "contact_line": "alex@example.com",
              "summary": "Engenheiro sênior com Inglês fluente.",
              "skills": ["C#", "React"],
              "experiences": [{ "role": "Desenvolvedor Sênior", "company": "Beta", "period": "2020 - 2025", "bullets": ["APIs com C# e React."] }],
              "projects": [],
              "education": [],
              "languages": ["Português", "Inglês fluente"]
            }
            """);
        var service = new AtsResumeService(dbContext, chatClient, new StubHostEnvironment());

        var preview = await service.GenerateCustomAsync(job.Id, null, "preview");

        var html = System.Net.WebUtility.HtmlDecode(preview.Html);
        Assert.Equal("en", preview.Language);
        Assert.Contains("<html lang=\"en\">", html);
        Assert.Contains("Advanced English", html);
        Assert.DoesNotContain("Fluent English", html);
        Assert.DoesNotContain("Inglês fluente", html);
        Assert.DoesNotContain("Inglês avançado", html);
    }

    [Fact]
    public async Task GenerateCustomAsync_PortugueseJobWithoutEnglishProficiency_ShouldStayPortuguese()
    {
        await using var testDb = await TestDb.CreateAsync();
        var dbContext = testDb.Db;

        dbContext.UserProfiles.Add(new UserProfile
        {
            FullName = "Alex Example",
            Email = "alex@example.com",
            SourceType = "json",
            RawText = "# Alex Example\n\nEngenheiro de Software Full Stack Sênior | C# / .NET\n\n" +
                      "Comunicação diária em inglês com equipes internacionais. C# e React em produção."
        });
        var job = new JobOffer
        {
            Title = "Pessoa desenvolvedora Fullstack Sênior",
            Company = "Acme",
            Description = "Buscamos pessoa desenvolvedora com experiência em C# e React para atuar " +
                          "no desenvolvimento de sistemas, com responsabilidades de evolução da " +
                          "plataforma em equipe remota e conhecimento de microsserviços."
        };
        dbContext.JobOffers.Add(job);
        await dbContext.SaveChangesAsync();

        // Modelo devolve em inglês; a guarda força português.
        var chatClient = new StubAtsChatClient("""
            {
              "language": "en",
              "full_name": "Alex Example",
              "target_title": "Senior Full Stack Software Engineer",
              "contact_line": "alex@example.com",
              "summary": "Senior engineer with Fluent English.",
              "skills": ["C#", "React"],
              "experiences": [{ "role": "Senior Developer", "company": "Beta", "period": "2020 - 2025", "bullets": ["APIs with C# and React."] }],
              "projects": [],
              "education": [],
              "languages": ["Portuguese", "Fluent English"]
            }
            """);
        var service = new AtsResumeService(dbContext, chatClient, new StubHostEnvironment());

        var preview = await service.GenerateCustomAsync(job.Id, null, "preview");

        var html = System.Net.WebUtility.HtmlDecode(preview.Html);
        Assert.Equal("pt", preview.Language);
        Assert.Contains("<html lang=\"pt-BR\">", html);
        Assert.Contains("RESUMO PROFISSIONAL", html);
        Assert.Contains("EXPERIÊNCIA PROFISSIONAL", html);
        Assert.Contains("Inglês fluente", html);
        Assert.DoesNotContain("Fluent English", html);
        Assert.Contains("Engenheiro de Software Full Stack Sênior", html);
    }

    private sealed class StubAtsChatClient(string json) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json)));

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
