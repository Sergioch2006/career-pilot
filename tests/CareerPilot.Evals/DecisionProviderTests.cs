using System.Net;
using System.Text;
using System.Text.Json;
using CareerPilot.Api.Options;
using CareerPilot.Api.Services;
using Microsoft.Extensions.Options;
using Xunit;

namespace CareerPilot.Evals;

/// <summary>
/// Provedor local de decisão (Kev) + política de limiar/fallback.
/// Sem rede: HttpMessageHandler falso. Regras do eval 2026-12-28:
/// evidência aceita direto; elegibilidade só fora de [0,35; 0,65] e nunca
/// exclui por liderança com mentoria no texto; relevância só ranking.
/// </summary>
public class DecisionProviderTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _respond;

        public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) =>
            _respond = respond;

        public int Calls { get; private set; }
        public string? LastBody { get; private set; }
        public string? LastUrl { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            LastUrl = request.RequestUri?.ToString();
            LastBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return await _respond(request, cancellationToken);
        }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static KevDecisionProvider Provider(
        HttpMessageHandler handler, DecisionOptions? options = null) =>
        new(new HttpClient(handler), Options.Create(options ?? new DecisionOptions()));

    private static DecisionResult ResultWith(double probability, string id = "q") =>
        new(true, KevDecisionProvider.Name, null,
            new Dictionary<string, DecisionAnswer>
            {
                [id] = new(id, DecisionQuestionType.Noul, probability, null, null,
                    new Dictionary<string, double>
                    {
                        ["true"] = probability,
                        ["false"] = 1 - probability
                    },
                    null)
            },
            1);

    // ---------- KevDecisionProvider: contrato System One ----------

    [Fact]
    public async Task Provider_ParsesNoulChoiceAndScore_AndSendsTypedQuestions()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json("""
            {
              "answers": {
                "hana": { "type": "noul", "noul": 0.97 },
                "team": { "type": "choice", "choice": "backend", "confidence": 0.6,
                          "probabilities": { "backend": 0.8, "frontend": 0.2 } },
                "relevance": { "type": "score", "score": 2.02, "confidence": 0.02,
                               "legend": { "0": "Irrelevant", "1": "Weak", "2": "Relevant", "3": "Highly" },
                               "probabilities": { "0": 0.11, "1": 0.14, "2": 0.36, "3": 0.39 } }
              },
              "latency_ms": 1600,
              "usage": { "input_tokens": 100 }
            }
            """)));
        var provider = Provider(handler);

        var result = await provider.DecideAsync("Candidate inventory: SAP HANA.", [
            new DecisionQuestion("hana", DecisionQuestionType.Noul,
                "Does the inventory evidence SAP HANA experience?"),
            new DecisionQuestion("team", DecisionQuestionType.Choice,
                "Which team?", Options: new Dictionary<string, string?>
                {
                    ["backend"] = ".NET APIs",
                    ["frontend"] = null
                }),
            new DecisionQuestion("relevance", DecisionQuestionType.Score,
                "How relevant?", Criteria: ["Irrelevant", "Weak", "Relevant", "Highly"])
        ]);

        Assert.True(result.Available);
        Assert.Equal("kev", result.Provider);
        Assert.Equal(0.97, result.Answers["hana"].Probability);
        Assert.Equal(0.03, result.Answers["hana"].Probabilities["false"], precision: 10);
        Assert.Equal("backend", result.Answers["team"].Choice);
        Assert.Equal(0.8, result.Answers["team"].Probability);
        Assert.Equal(2.02, result.Answers["relevance"].Score);
        Assert.Equal(0.39, result.Answers["relevance"].Probabilities["3"]);

        Assert.Equal("http://127.0.0.1:8009/v1/systemone", handler.LastUrl);
        using var sent = JsonDocument.Parse(handler.LastBody!);
        var questions = sent.RootElement.GetProperty("questions");
        Assert.Equal("noul", questions.GetProperty("hana").GetProperty("type").GetString());
        Assert.Equal("choice", questions.GetProperty("team").GetProperty("type").GetString());
        Assert.Equal(".NET APIs",
            questions.GetProperty("team").GetProperty("criteria").GetProperty("backend").GetString());
        Assert.Equal(JsonValueKind.Null,
            questions.GetProperty("team").GetProperty("criteria").GetProperty("frontend").ValueKind);
        Assert.Equal("score", questions.GetProperty("relevance").GetProperty("type").GetString());
        Assert.Equal(4, questions.GetProperty("relevance").GetProperty("criteria").GetArrayLength());
        Assert.Equal("kev-latest", sent.RootElement.GetProperty("model").GetString());
    }

    [Fact]
    public async Task Provider_KevDown_ReturnsUnavailableWithoutThrowing()
    {
        var handler = new StubHandler((_, _) =>
            throw new HttpRequestException("connection refused"));
        var result = await Provider(handler).DecideAsync("state", [
            new DecisionQuestion("q", DecisionQuestionType.Noul, "Yes?")
        ]);

        Assert.False(result.Available);
        Assert.Equal("unreachable", result.UnavailableReason);
        Assert.Empty(result.Answers);
    }

    [Fact]
    public async Task Provider_Timeout_ReturnsUnavailableWithoutThrowing()
    {
        var handler = new StubHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return Json("{}");
        });
        var provider = Provider(handler, new DecisionOptions { TimeoutSeconds = 1 });

        var result = await provider.DecideAsync("state", [
            new DecisionQuestion("q", DecisionQuestionType.Noul, "Yes?")
        ]);

        Assert.False(result.Available);
        Assert.Equal("timeout", result.UnavailableReason);
    }

    [Fact]
    public async Task Provider_Disabled_NeverCallsKev()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json("{}")));
        var provider = Provider(handler, new DecisionOptions { Enabled = false });

        var result = await provider.DecideAsync("state", [
            new DecisionQuestion("q", DecisionQuestionType.Noul, "Yes?")
        ]);

        Assert.False(result.Available);
        Assert.Equal("disabled", result.UnavailableReason);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Provider_HttpError_AndInvalidJson_ReturnUnavailable()
    {
        var httpError = await Provider(new StubHandler((_, _) =>
                Task.FromResult(Json("busy", HttpStatusCode.ServiceUnavailable))))
            .DecideAsync("state", [new DecisionQuestion("q", DecisionQuestionType.Noul, "Yes?")]);
        Assert.False(httpError.Available);
        Assert.Equal("http_503", httpError.UnavailableReason);

        var invalid = await Provider(new StubHandler((_, _) =>
                Task.FromResult(Json("not json"))))
            .DecideAsync("state", [new DecisionQuestion("q", DecisionQuestionType.Noul, "Yes?")]);
        Assert.False(invalid.Available);
        Assert.Equal("invalid_response", invalid.UnavailableReason);
    }

    // ---------- DecisionPolicy: limiar + fallback ----------

    [Theory]
    [InlineData(0.99, true)]
    [InlineData(0.51, true)]   // evidência aceita direto, mesmo perto de 0,5
    [InlineData(0.49, false)]
    [InlineData(0.01, false)]
    public void Policy_Evidence_AcceptsDirectly(double probability, bool expected)
    {
        var decision = DecisionPolicy.EvaluateEvidence(ResultWith(probability), "q");

        Assert.Equal(DecisionVerdict.Accepted, decision.Verdict);
        Assert.Equal(expected, decision.Value);
        Assert.Equal(DecisionPolicy.ReasonEvidenceDirect, decision.Reason);
    }

    [Fact]
    public void Policy_Evidence_UnavailableProvider_FallsBack()
    {
        var decision = DecisionPolicy.EvaluateEvidence(
            DecisionResult.Unavailable("kev", "unreachable"), "q");

        Assert.Equal(DecisionVerdict.Unavailable, decision.Verdict);
        Assert.Equal("unreachable", decision.Reason);
        Assert.Null(decision.Value);
    }

    [Theory]
    [InlineData(0.99, true)]
    [InlineData(0.66, true)]
    [InlineData(0.34, false)]
    [InlineData(0.02, false)]
    public void Policy_Eligibility_OutsideBand_Decides(double probability, bool expected)
    {
        var decision = DecisionPolicy.EvaluateEligibility(
            ResultWith(probability), "q", "Vaga remota .NET", false, 0.35, 0.65);

        Assert.Equal(DecisionVerdict.Accepted, decision.Verdict);
        Assert.Equal(expected, decision.Value);
    }

    [Theory]
    [InlineData(0.35)]  // bordas da faixa são incerteza
    [InlineData(0.51)]  // caso do eval: mentoria lida como liderança
    [InlineData(0.65)]
    public void Policy_Eligibility_InsideBand_NeedsFallback(double probability)
    {
        var decision = DecisionPolicy.EvaluateEligibility(
            ResultWith(probability), "q", "Vaga remota .NET", true, 0.35, 0.65);

        Assert.Equal(DecisionVerdict.NeedsFallback, decision.Verdict);
        Assert.Equal(DecisionPolicy.ReasonUncertainBand, decision.Reason);
        Assert.Null(decision.Value);
    }

    [Theory]
    [InlineData("Mentorar em práticas, ferramentas e conceitos de testes.")]
    [InlineData("Technical mentoring of the team on testing practices.")]
    [InlineData("Atuar com mentoria técnica dos desenvolvedores.")]
    public void Policy_LeadershipWithMentoring_AlwaysFallsBack(string posting)
    {
        // Mesmo com p alto (erro do eval p=0,70), exclusão por
        // liderança nunca sai do provedor local quando há mentoria.
        var decision = DecisionPolicy.EvaluateEligibility(
            ResultWith(0.95), "q", posting, isLeadershipQuestion: true, 0.35, 0.65);

        Assert.Equal(DecisionVerdict.NeedsFallback, decision.Verdict);
        Assert.Equal(DecisionPolicy.ReasonMentoringGuard, decision.Reason);
    }

    [Fact]
    public void Policy_MentoringGuard_OnlyForLeadershipQuestion()
    {
        var decision = DecisionPolicy.EvaluateEligibility(
            ResultWith(0.98), "q", "Mentorar em práticas de testes; backend .NET.",
            isLeadershipQuestion: false, 0.35, 0.65);

        Assert.Equal(DecisionVerdict.Accepted, decision.Verdict);
        Assert.True(decision.Value);
    }

    [Fact]
    public void Policy_ContainsMentoring_DoesNotMatchUnrelatedWords()
    {
        Assert.False(DecisionPolicy.ContainsMentoring("Momentum e entrega contínua."));
        Assert.False(DecisionPolicy.ContainsMentoring(null));
        Assert.True(DecisionPolicy.ContainsMentoring("mentorship program"));
    }

    [Fact]
    public void Policy_Relevance_RanksRelativelyWithoutAbsoluteThreshold()
    {
        var items = new[]
        {
            (Name: "consultoria", Score: (double?)2.02),
            (Name: "Sem score", Score: (double?)null),
            (Name: "empresa de energia", Score: (double?)2.7),
            (Name: "Fraca", Score: (double?)0.2) // score baixo continua no ranking
        };

        var ranked = DecisionPolicy.RankByRelevance(items, i => i.Score);

        Assert.Equal(["empresa de energia", "consultoria", "Fraca", "Sem score"],
            ranked.Select(i => i.Name));
    }

    // ---------- EvidenceAdvisoryService ----------

    [Fact]
    public async Task EvidenceAdvisory_MapsVerdictsPerTerm()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(Json("""
            { "answers": {
                "q0": { "type": "noul", "noul": 0.97 },
                "q1": { "type": "noul", "noul": 0.03 }
            } }
            """)));
        var service = new EvidenceAdvisoryService(Provider(handler));

        var report = await service.CheckAsync(
            "Inventário: SAP HANA em sistema corporativo.", ["SAP HANA", "AKS"]);

        Assert.True(report.Available);
        Assert.Equal("evidenced", report.Items[0].Verdict);
        Assert.Equal(0.97, report.Items[0].Probability);
        Assert.Equal("not_evidenced", report.Items[1].Verdict);
        Assert.Contains("Does the inventory evidence experience with SAP HANA?",
            handler.LastBody);
    }

    [Fact]
    public async Task EvidenceAdvisory_KevDown_ReportsUnavailablePerTerm()
    {
        var handler = new StubHandler((_, _) =>
            throw new HttpRequestException("connection refused"));
        var service = new EvidenceAdvisoryService(Provider(handler));

        var report = await service.CheckAsync("Inventário.", ["AKS", "Blazor"]);

        Assert.False(report.Available);
        Assert.Equal("unreachable", report.Reason);
        Assert.All(report.Items, item => Assert.Equal("unavailable", item.Verdict));
    }
}
