using System.Text.Json.Nodes;
using CareerPilot.Api.Models;
using CareerPilot.Api.Options;
using CareerPilot.Api.Services;
using Xunit;

namespace CareerPilot.Evals;

/// <summary>
/// Fase 7.1/7.2: orçamento determinístico do recorte ATS e seleção de
/// ProfileQA por vaga. O inventário cresce; o currículo enviado, não.
/// </summary>
public class AtsBudgetTests
{
    [Fact]
    public void Apply_ShouldTrimSkillsProjectsAndBulletsToBudget()
    {
        var payload = JsonNode.Parse("""
            {
              "skills": ["a","b","c","d"],
              "projects": [{"name":"p1"},{"name":"p2"},{"name":"p3"}],
              "experiences": [
                { "role": "Relevante", "bullets": ["1","2","3","4"] },
                { "role": "Antiga", "bullets": ["1","2","3"] }
              ]
            }
            """);
        var budget = new AtsBudgetOptions
        {
            MaxSkills = 3,
            MaxProjects = 2,
            RelevantExperienceCount = 1,
            MaxBulletsRelevantExperience = 3,
            MaxBulletsOtherExperience = 1
        };

        var cuts = AtsBudgetEnforcer.Apply(payload, budget);

        Assert.Equal(3, payload!["skills"]!.AsArray().Count);
        Assert.Equal(2, payload["projects"]!.AsArray().Count);
        Assert.Equal(3, payload["experiences"]![0]!["bullets"]!.AsArray().Count);
        Assert.Equal(1, payload["experiences"]![1]!["bullets"]!.AsArray().Count);
        Assert.Equal(4, cuts.Count);
    }

    [Fact]
    public void Apply_WithinBudget_ShouldNotCut()
    {
        var payload = JsonNode.Parse("""{ "skills": ["a"], "experiences": [] }""");
        var cuts = AtsBudgetEnforcer.Apply(payload, new AtsBudgetOptions());
        Assert.Empty(cuts);
    }

    [Fact]
    public void Select_ShouldKeepPromotedAndRankByJobTerms()
    {
        var qas = new List<ProfileQA>
        {
            new() { Id = 1, Question = "Churrasco?", Answer = "Picanha no ponto", Category = "geral" },
            new() { Id = 2, Question = "Kafka?", Answer = "Mensageria com RabbitMQ e Azure Service Bus", Category = "job-gap" },
            new() { Id = 3, Question = "Entra ID?", Answer = "RBAC com Entra ID em produção", Category = "prep-promotion" },
            new() { Id = 4, Question = "Praia?", Answer = "Balneário Camboriú", Category = "geral" }
        };

        var selected = ProfileQaSelector.Select(
            qas, "Vaga .NET com Kafka, RabbitMQ e Azure", max: 2);

        Assert.Equal([2, 3], selected.Select(q => q.Id).ToArray());
    }

    [Fact]
    public void Select_UnderLimit_ShouldReturnAll()
    {
        var qas = new List<ProfileQA>
        {
            new() { Id = 1, Question = "Q?", Answer = "A" }
        };
        Assert.Single(ProfileQaSelector.Select(qas, "qualquer vaga", max: 12));
    }

    [Fact]
    public void Coverage_ShouldReportPresentMissingAndSizes()
    {
        var report = AtsCoverageCalculator.Calculate(
            """{ "stack": ["C#", ".NET", "Azure Service Bus", "Kafka", "Kubernetes"] }""",
            """
            {
              "skills": ["C#", ".NET", "Azure", "Service Bus"],
              "experiences": [{ "role": "Senior", "bullets": ["a", "b"] }],
              "projects": [{ "name": "CareerPilot" }]
            }
            """,
            profileQaSelected: 3,
            profileQaTotal: 9);

        Assert.Equal(5, report.KeywordsTotal);
        Assert.Equal(3, report.KeywordsPresent);
        Assert.Equal(["Kafka", "Kubernetes"], report.MissingKeywords);
        Assert.Equal(4, report.SkillsCount);
        Assert.Equal(2, report.BulletsCount);
        Assert.Equal(3, report.ProfileQaSelected);
        Assert.Equal(9, report.ProfileQaTotal);
    }

    [Fact]
    public void Coverage_ShouldFlagMissingTermThatExistsInInventory()
    {
        var report = AtsCoverageCalculator.Calculate(
            """{ "stack": ["C#", "Python", "Datadog"] }""",
            """{ "skills": ["C#"], "experiences": [] }""",
            profileQaSelected: 0,
            profileQaTotal: 0,
            inventoryText: "C#, Python com Robot Framework, UiPath (RPA)");

        Assert.Equal(["Python", "Datadog"], report.MissingKeywords);
        Assert.Equal(["Python"], report.MissingButInInventory);
    }

    [Fact]
    public void EnsureStackKeywords_ShouldInjectExactTermWithEvidenceOnly()
    {
        var payload = JsonNode.Parse("""{ "skills": ["C#"], "experiences": [] }""");
        var injected = AtsKeywordEnforcer.EnsureStackKeywords(
            payload,
            """{ "stack": ["C#", "Python", "RPA", "Datadog"] }""",
            "Python e RPA (UiPath) em produção; C# sênior",
            new AtsBudgetOptions());

        Assert.Equal(["Python", "RPA"], injected);
        var skills = payload!["skills"]!.AsArray()
            .Select(s => s!.GetValue<string>()).ToArray();
        Assert.Equal(["C#", "Python", "RPA"], skills);
    }

    [Fact]
    public void EnsureStackKeywords_ShouldRespectSkillsCap()
    {
        var payload = JsonNode.Parse("""{ "skills": ["C#", "React"], "experiences": [] }""");
        var injected = AtsKeywordEnforcer.EnsureStackKeywords(
            payload,
            """{ "stack": ["Python"] }""",
            "Python em produção",
            new AtsBudgetOptions { MaxSkills = 2 });

        Assert.Empty(injected);
    }

    [Fact]
    public void DefaultBudget_ShouldAllowRichCut()
    {
        var budget = new AtsBudgetOptions();
        Assert.True(budget.MaxSkills >= 32);
        Assert.True(budget.MaxBulletsRelevantExperience >= 6);
        Assert.True(budget.MaxBulletsOtherExperience >= 3);
        Assert.True(budget.RelevantExperienceCount >= 4);
    }

    [Fact]
    public void Validator_ShouldRejectEmptyPayload()
    {
        var payload = JsonNode.Parse(
            """{ "summary": "", "skills": [], "experiences": [] }""");
        Assert.Equal(3, AtsPayloadValidator.Validate(payload).Count);
    }

    [Fact]
    public void Validator_ShouldAcceptRichPayload()
    {
        var payload = JsonNode.Parse(
            """{ "summary": "Sênior .NET", "skills": ["C#"], "experiences": [{ "role": "Dev", "bullets": ["x"] }] }""");
        Assert.Empty(AtsPayloadValidator.Validate(payload));
    }

    [Fact]
    public void Coverage_ShouldCountPascalCasePayload()
    {
        var report = AtsCoverageCalculator.Calculate(
            """{ "stack": ["C#"] }""",
            """{ "Skills": ["C#", "React"], "Experiences": [{ "Role": "Dev", "Bullets": ["a", "b", "c"] }], "Projects": [] }""",
            profileQaSelected: 0,
            profileQaTotal: 0);

        Assert.Equal(2, report.SkillsCount);
        Assert.Equal(1, report.ExperiencesCount);
        Assert.Equal(3, report.BulletsCount);
    }

    [Fact]
    public void Strip_ShouldRemoveUnevidencedTechSkillsAndFixVariant()
    {
        var payload = JsonNode.Parse(
            """{ "summary": "Integrações com SAP S/4HANA via Qlik", "skills": ["C#", "Python", "RPA (UiPath)", "Azure Kubernetes Service (AKS)", "Datadog", "SAP S/4HANA", "controle de versionamento", "Inglês fluente"], "experiences": [{ "role": "Dev", "bullets": ["x"] }] }""");
        var stripped = AtsUnevidencedSkillStripper.Strip(
            payload,
            """{ "desejaveis": ["Experiência com Azure Kubernetes Service (AKS)", "Conhecimento em Datadog", "Familiaridade com SAP S/4HANA", "Conhecimento em Python", "Experiência com RPA"], "obrigatorios": ["Git e controle de versionamento", "Inglês fluente"] }""",
            "C#, Python, RPA (UiPath), SAP HANA, Git, comunicação diária em inglês");

        Assert.Equal(
            ["SAP S/4HANA", "Datadog", "Azure Kubernetes Service (AKS)"],
            stripped);
        var skills = payload!["skills"]!.AsArray()
            .Select(s => s!.GetValue<string>()).ToArray();
        Assert.Equal(
            ["C#", "Python", "RPA (UiPath)", "controle de versionamento", "Inglês fluente"],
            skills);
        Assert.Contains("SAP HANA", payload["summary"]!.GetValue<string>());
        Assert.DoesNotContain("S/4HANA", payload["summary"]!.GetValue<string>());
    }

    [Fact]
    public void Coverage_WithoutRequirements_ShouldBeEmptyNotError()
    {
        var report = AtsCoverageCalculator.Calculate(null, null, 0, 0);
        Assert.Equal(0, report.KeywordsTotal);
        Assert.Empty(report.MissingKeywords);
    }
}
