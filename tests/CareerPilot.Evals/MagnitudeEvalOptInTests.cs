using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace CareerPilot.Evals;

/// <summary>
/// Eval real contra o Magnitude local — opt-in explícito, fora da suíte padrão
/// (princípio: teste de CI é determinístico; qualidade de modelo se mede
/// separadamente). Para rodar: CAREERPILOT_EVAL_MAGNITUDE=1 e
/// dotnet test --filter Category=EvalOptIn
/// Modelo via CAREERPILOT_EVAL_MODEL (padrão: Muse Glimmer 1.5 30B IQ2).
/// </summary>
[Trait("Category", "EvalOptIn")]
public class MagnitudeEvalOptInTests
{
    [SkippableFact]
    public async Task MagnitudeLocal_ShouldAnswerStructuredJson()
    {
        Skip.IfNot(
            Environment.GetEnvironmentVariable("CAREERPILOT_EVAL_MAGNITUDE") == "1",
            "Eval opt-in: defina CAREERPILOT_EVAL_MAGNITUDE=1 com o Magnitude local rodando.");

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        var response = await http.PostAsJsonAsync(
            "http://127.0.0.1:10100/inference/v1/chat/completions",
            new
            {
                model = Environment.GetEnvironmentVariable("CAREERPILOT_EVAL_MODEL")
                    ?? "hf:magnitudedev/Muse-Glimmer-1.5-30B-GGUF/IQ2_XXS/Muse-Glimmer-1.5-30B-IQ2_XXS.gguf",
                reasoning_effort = "low",
                messages = new[]
                {
                    new { role = "system", content = "Responda apenas JSON valido, sem markdown." },
                    new
                    {
                        role = "user",
                        content = "Retorne {\"match_score\": numero de 0 a 100, \"gaps\": [strings]} " +
                                  "para um desenvolvedor .NET senior com React, sem Kafka, " +
                                  "aplicando a uma vaga .NET senior remota que pede Kafka."
                    }
                },
                max_tokens = 1000
            });
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var content = body.GetProperty("choices")[0].GetProperty("message")
            .GetProperty("content").GetString()!;
        var inner = JsonDocument.Parse(content).RootElement;
        var score = inner.GetProperty("match_score").GetDecimal();
        Assert.InRange(score, 0m, 100m);
        Assert.True(inner.TryGetProperty("gaps", out _), "JSON sem campo gaps: " + content);
    }
}
