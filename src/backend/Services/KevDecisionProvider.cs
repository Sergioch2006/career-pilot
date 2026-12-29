using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CareerPilot.Api.Options;
using CareerPilot.Api.Telemetry;
using Microsoft.Extensions.Options;

namespace CareerPilot.Api.Services;

/// <summary>
/// Cliente do Kev local (POST {BaseUrl}/v1/systemone, contrato System One).
/// Advisory apenas: qualquer falha (desligado, Kev parado, timeout, HTTP,
/// JSON inválido) vira resultado indisponível com motivo — nunca lança para
/// o chamador, exceto cancelamento pedido pelo próprio chamador. O texto de
/// estado (inventário/anúncio) nunca vai para log; só provedor, contagem de
/// perguntas, latência e motivo de fallback.
/// </summary>
public class KevDecisionProvider : IDecisionProvider
{
    public const string Name = "kev";

    private readonly HttpClient _httpClient;
    private readonly DecisionOptions _options;
    private readonly IGpuOrchestrator? _gpu;
    private readonly ILogger<KevDecisionProvider>? _logger;

    public KevDecisionProvider(
        HttpClient httpClient,
        IOptions<DecisionOptions>? options = null,
        IGpuOrchestrator? gpu = null,
        ILogger<KevDecisionProvider>? logger = null)
    {
        _httpClient = httpClient;
        _options = options?.Value ?? new DecisionOptions();
        _gpu = gpu;
        _logger = logger;
    }

    public string ProviderName => Name;

    public async Task<DecisionResult> DecideAsync(
        string state,
        IReadOnlyList<DecisionQuestion> questions,
        CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return Unavailable("disabled", 0);
        }

        if (questions.Count == 0)
        {
            return Unavailable("no_questions", 0);
        }

        // Ciclo de vida sob demanda: o lote pede a GPU ao orquestrador
        // (sobe o Kev se livre; se o Magnitude estiver ativo, fallback sem
        // contender). BeginKevUse segura o idle-stop durante o lote.
        using var gpuUse = _gpu?.BeginKevUse();
        if (_options.AutoStart && _gpu is not null)
        {
            var ensure = await _gpu.EnsureKevAsync(cancellationToken);
            if (!ensure.Ready)
            {
                return Unavailable(ensure.Reason ?? "gpu_unavailable", 0);
            }
        }

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var payload = BuildPayload(state, questions);
            var url = $"{_options.BaseUrl.TrimEnd('/')}/v1/systemone";

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _options.TimeoutSeconds)));

            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var response = await _httpClient.PostAsync(url, content, timeoutCts.Token);
            stopwatch.Stop();

            if (!response.IsSuccessStatusCode)
            {
                return Unavailable($"http_{(int)response.StatusCode}", stopwatch.Elapsed.TotalMilliseconds);
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var answers = ParseAnswers(body, questions);
            if (answers is null)
            {
                return Unavailable("invalid_response", stopwatch.Elapsed.TotalMilliseconds);
            }

            CareerPilotTelemetry.RecordDecisionRequest(Name, available: true, stopwatch.Elapsed.TotalMilliseconds);
            _logger?.LogInformation(
                "Decision provider {Provider} answered {QuestionCount} question(s) in {LatencyMs:F0} ms.",
                Name, questions.Count, stopwatch.Elapsed.TotalMilliseconds);

            return new DecisionResult(true, Name, null, answers, stopwatch.Elapsed.TotalMilliseconds);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Cancelamento do chamador propaga; timeout nosso vira fallback.
            throw;
        }
        catch (OperationCanceledException)
        {
            stopwatch.Stop();
            return Unavailable("timeout", stopwatch.Elapsed.TotalMilliseconds);
        }
        catch (HttpRequestException)
        {
            stopwatch.Stop();
            return Unavailable("unreachable", stopwatch.Elapsed.TotalMilliseconds);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or UriFormatException)
        {
            stopwatch.Stop();
            return Unavailable("invalid_response", stopwatch.Elapsed.TotalMilliseconds);
        }
    }

    private DecisionResult Unavailable(string reason, double latencyMs)
    {
        CareerPilotTelemetry.RecordDecisionRequest(Name, available: false, latencyMs);
        CareerPilotTelemetry.RecordDecisionFallback(Name, reason);
        _logger?.LogInformation(
            "Decision provider {Provider} unavailable ({Reason}); falling back. Latency {LatencyMs:F0} ms.",
            Name, reason, latencyMs);
        return DecisionResult.Unavailable(Name, reason, latencyMs);
    }

    private string BuildPayload(string state, IReadOnlyList<DecisionQuestion> questions)
    {
        var questionsNode = new JsonObject();
        foreach (var question in questions)
        {
            var node = new JsonObject
            {
                ["type"] = question.Type switch
                {
                    DecisionQuestionType.Choice => "choice",
                    DecisionQuestionType.Score => "score",
                    _ => "noul"
                },
                ["instructions"] = question.Instructions
            };

            if (question.Type == DecisionQuestionType.Choice && question.Options is { Count: > 0 })
            {
                var criteria = new JsonObject();
                foreach (var (option, description) in question.Options)
                {
                    criteria[option] = description is null ? null : JsonValue.Create(description);
                }
                node["criteria"] = criteria;
            }
            else if (question.Type == DecisionQuestionType.Score && question.Criteria is { Count: > 0 })
            {
                var criteria = new JsonArray();
                foreach (var level in question.Criteria)
                {
                    criteria.Add(level);
                }
                node["criteria"] = criteria;
            }

            questionsNode[question.Id] = node;
        }

        var root = new JsonObject
        {
            ["state"] = state,
            ["model"] = _options.Model,
            ["questions"] = questionsNode
        };
        return root.ToJsonString();
    }

    private static Dictionary<string, DecisionAnswer>? ParseAnswers(
        string body,
        IReadOnlyList<DecisionQuestion> questions)
    {
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("answers", out var answersNode) ||
            answersNode.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var answers = new Dictionary<string, DecisionAnswer>();
        foreach (var question in questions)
        {
            if (!answersNode.TryGetProperty(question.Id, out var node) ||
                node.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            answers[question.Id] = question.Type switch
            {
                DecisionQuestionType.Choice => ParseChoice(question.Id, node),
                DecisionQuestionType.Score => ParseScore(question.Id, node),
                _ => ParseNoul(question.Id, node)
            };
        }

        return answers.Count > 0 ? answers : null;
    }

    private static DecisionAnswer ParseNoul(string id, JsonElement node)
    {
        var probability = GetDouble(node, "noul");
        var probabilities = new Dictionary<string, double>();
        if (probability is { } p)
        {
            p = Clamp01(p);
            probabilities["true"] = p;
            probabilities["false"] = 1 - p;
            probability = p;
        }

        return new DecisionAnswer(
            id, DecisionQuestionType.Noul, probability, null, null,
            probabilities, GetDouble(node, "confidence"));
    }

    private static DecisionAnswer ParseChoice(string id, JsonElement node)
    {
        var choice = node.TryGetProperty("choice", out var choiceNode) &&
                     choiceNode.ValueKind == JsonValueKind.String
            ? choiceNode.GetString()
            : null;
        var probabilities = ParseProbabilities(node);
        double? probability = choice is not null && probabilities.TryGetValue(choice, out var p)
            ? p
            : null;

        return new DecisionAnswer(
            id, DecisionQuestionType.Choice, probability, choice, null,
            probabilities, GetDouble(node, "confidence"));
    }

    private static DecisionAnswer ParseScore(string id, JsonElement node)
    {
        return new DecisionAnswer(
            id, DecisionQuestionType.Score, null, null,
            GetDouble(node, "score"), ParseProbabilities(node),
            GetDouble(node, "confidence"));
    }

    private static Dictionary<string, double> ParseProbabilities(JsonElement node)
    {
        var probabilities = new Dictionary<string, double>();
        if (node.TryGetProperty("probabilities", out var node2) &&
            node2.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in node2.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.Number &&
                    property.Value.TryGetDouble(out var value))
                {
                    probabilities[property.Name] = Clamp01(value);
                }
            }
        }

        return probabilities;
    }

    private static double? GetDouble(JsonElement node, string property) =>
        node.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetDouble(out var number)
            ? number
            : null;

    private static double Clamp01(double value) => Math.Clamp(value, 0, 1);
}
