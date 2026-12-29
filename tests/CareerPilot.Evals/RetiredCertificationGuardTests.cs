using System.Text.Json.Nodes;
using CareerPilot.Api.Services;
using Xunit;

namespace CareerPilot.Evals;

/// <summary>
/// AZ-204 aposentado em 31/07/2026, substituído pelo AI-200: nenhuma
/// sugestão de estudo pode recomendar a trilha antiga.
/// </summary>
public class RetiredCertificationGuardTests
{
    [Fact]
    public void Apply_RewritesAz204SuggestionInGapCard()
    {
        var json = """
            {
              "gaps_e_estudos": [
                {
                  "topico": "Certificação cloud e aprofundamento em serviços gerenciados Azure",
                  "prioridade": "baixa",
                  "plano_estudo": "Avaliar trilha AZ-204 ou equivalente, com foco em API Management, Service Bus, Azure SQL, monitoramento e segurança de APIs."
                }
              ]
            }
            """;

        var result = RetiredCertificationGuard.ApplyToAnalysisJson(json);
        var plano = JsonNode.Parse(result)!["gaps_e_estudos"]![0]!["plano_estudo"]!.GetValue<string>();

        Assert.Contains("AI-200 (Azure AI Cloud Developer Associate", plano);
        Assert.Contains("aposentado em 31/07/2026", plano);
        Assert.Contains("Service Bus", plano);
        Assert.DoesNotContain("trilha AZ-204", plano);
    }

    [Fact]
    public void Apply_LeavesRequirementsAndOtherFieldsUntouched()
    {
        var json = """
            {
              "requirements": { "desejaveis": ["Certificação AZ-204"] },
              "gaps_e_estudos": [
                { "topico": "Kafka", "prioridade": "alta", "plano_estudo": "Estudar Kafka." }
              ]
            }
            """;

        var result = RetiredCertificationGuard.ApplyToAnalysisJson(json);

        Assert.Equal(json, result);
    }

    [Fact]
    public void Apply_HandlesStringGapsAndInvalidJson()
    {
        var json = """{ "gaps_e_estudos": ["Estudar para o AZ 204"] }""";
        var result = RetiredCertificationGuard.ApplyToAnalysisJson(json);
        Assert.Contains("AI-200", result);

        Assert.Equal("não é json", RetiredCertificationGuard.ApplyToAnalysisJson("não é json"));
    }
}
