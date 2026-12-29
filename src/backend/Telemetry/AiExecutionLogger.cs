using CareerPilot.Api.Data;
using CareerPilot.Api.Models;
using CareerPilot.Api.Services;
using Microsoft.Extensions.AI;

namespace CareerPilot.Api.Telemetry;

/// <summary>
/// Registro único de telemetria para toda chamada de LLM da aplicação
/// (análise, ATS, guia de entrevista, resposta ao recrutador, perguntas de
/// perfil, extração de contato). Antes só análise/reanálise gravavam log,
/// então o painel de custos não refletia o gasto real.
/// </summary>
public static class AiExecutionLogger
{
    public static async Task LogAsync(
        CareerPilotDbContext dbContext,
        string operation,
        int? jobOfferId,
        ChatResponse? response,
        long latencyMs,
        bool success,
        string? errorMessage,
        CancellationToken cancellationToken = default)
    {
        var provider = response?.AdditionalProperties?.TryGetValue(ResilientChatClient.ProviderKey, out var p) == true
            ? p?.ToString() ?? "Unknown"
            : "Unknown";
        var model = response?.AdditionalProperties?.TryGetValue(ResilientChatClient.ModelKey, out var m) == true
            ? m?.ToString() ?? "unknown"
            : "unknown";
        var usedFallback = response?.AdditionalProperties?.TryGetValue(ResilientChatClient.UsedFallbackKey, out var fb) == true
            && fb is true;

        var inputTokens = response?.Usage?.InputTokenCount ?? 0;
        var outputTokens = response?.Usage?.OutputTokenCount ?? 0;
        var totalTokens = response?.Usage?.TotalTokenCount ?? (inputTokens + outputTokens);
        var costUsd = response?.AdditionalProperties?.TryGetValue(ResilientChatClient.EstimatedCostKey, out var ec) == true
            && ec is decimal explicitCost
            ? explicitCost
            : CareerPilotTelemetry.EstimateCostUsd(provider, model, inputTokens, outputTokens);

        dbContext.AiExecutionLogs.Add(new AiExecutionLog
        {
            Operation = operation,
            JobOfferId = jobOfferId,
            Provider = provider,
            Model = model,
            UsedFallback = usedFallback,
            LatencyMs = latencyMs,
            InputTokens = inputTokens,
            OutputTokens = outputTokens,
            TotalTokens = totalTokens,
            EstimatedCostUsd = costUsd,
            Success = success,
            ErrorMessage = errorMessage,
            CreatedAt = DateTime.UtcNow
        });

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
