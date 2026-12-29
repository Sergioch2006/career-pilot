using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using CareerPilot.Api.Data;
using CareerPilot.Api.Models;
using CareerPilot.Api.Telemetry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace CareerPilot.Api.Services;

public interface IPrepEvaluationService
{
    Task<PrepAttempt> EvaluateAsync(int attemptId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Avaliação por rubrica de uma tentativa do módulo de preparação (Fase 6.2).
/// Lê o perfil ativo e as ProfileQA respondidas só como contexto factual;
/// escreve apenas na própria tentativa. Nunca sugere inventar experiência:
/// afirmações sem lastro vão para a lista "verificar".
/// </summary>
public class PrepEvaluationService : IPrepEvaluationService
{
    private readonly CareerPilotDbContext _dbContext;
    private readonly IChatClient _chatClient;
    private readonly IGpuOrchestrator? _gpu;

    public PrepEvaluationService(
        CareerPilotDbContext dbContext,
        IChatClient chatClient,
        IAiProviderFactory? providerFactory = null,
        IGpuOrchestrator? gpu = null)
    {
        _dbContext = dbContext;
        _chatClient = providerFactory?.GetClientForTask(Options.AiTaskType.PrepEvaluation) ?? chatClient;
        _gpu = gpu;
    }

    public async Task<PrepAttempt> EvaluateAsync(
        int attemptId,
        CancellationToken cancellationToken = default)
    {
        var attempt = await _dbContext.PrepAttempts
            .Include(a => a.PrepQuestion)
            .FirstOrDefaultAsync(a => a.Id == attemptId, cancellationToken)
            ?? throw new KeyNotFoundException($"Tentativa {attemptId} não encontrada.");
        var question = attempt.PrepQuestion!;

        var profile = await ActiveProfileResolver.GetActiveAsync(_dbContext, cancellationToken);
        var qaSection = "Sem respostas complementares registradas.";
        if (profile is not null)
        {
            var qaList = await _dbContext.ProfileQAs
                .AsNoTracking()
                .Where(q => q.UserProfileId == profile.Id && q.Answer != null)
                .OrderBy(q => q.Id)
                .Select(q => $"- [{q.Category ?? "geral"}] {q.Question} => {q.Answer}")
                .ToListAsync(cancellationToken);
            if (qaList.Count > 0) qaSection = string.Join("\n", qaList);
        }

        var language = question.Language == "en-US" ? "inglês (en-US)" : "português (pt-BR)";
        var systemPrompt = $$"""
            Você é um avaliador de respostas de entrevista técnica. Avalie a tentativa do candidato
            com rigor e honestidade, em {{language}}, retornando EXCLUSIVAMENTE um JSON válido:
            {
              "dimensoes": {
                "fundamentacao": { "nota": 0, "justificativa": "..." },
                "estrutura": { "nota": 0, "justificativa": "..." },
                "especificidade": { "nota": 0, "justificativa": "..." },
                "concisao": { "nota": 0, "justificativa": "..." }
              },
              "pontos_fortes": ["..."],
              "melhorias": ["..."],
              "verificar": ["..."],
              "roteiro_sugerido": ["..."]
            }
            Regras:
            - Notas de 0 a 5 por dimensão: fundamentação factual, estrutura (contexto, ação, resultado),
              especificidade (números, tecnologias, decisões concretas) e concisão.
            - NUNCA sugira inventar experiência. Afirmações da resposta que não têm lastro no currículo
              ou nas respostas complementares vão para "verificar", para o candidato confirmar.
            - "melhorias": no máximo 3, priorizadas e acionáveis.
            - "roteiro_sugerido": esqueleto em tópicos para a próxima tentativa, NÃO uma resposta pronta.
            """;

        var userPrompt = $"""
            ## Pergunta
            {question.Question}

            ## Tentativa do candidato
            {attempt.Answer}

            ## Currículo (referência factual, somente leitura)
            {profile?.RawText ?? "Sem perfil ativo."}

            ## Respostas Complementares (ProfileQA)
            {qaSection}
            """;

        // Magnitude sob demanda: orquestrador sequencial de GPU
        // (para o Kev nosso se preciso; nunca contende). Se nao subir,
        // o ResilientChatClient segue retry/backoff -> fallback pago.
        using var gpuUse = _gpu?.BeginMagnitudeUse();
        if (_gpu is not null) await _gpu.EnsureMagnitudeAsync(cancellationToken);
        var sw = Stopwatch.StartNew();
        ChatResponse response;
        try
        {
            response = await _chatClient.GetResponseAsync(
                [
                    new ChatMessage(ChatRole.System, systemPrompt),
                    new ChatMessage(ChatRole.User, userPrompt)
                ],
                new ChatOptions { ResponseFormat = ChatResponseFormat.Json },
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            await AiExecutionLogger.LogAsync(
                _dbContext, "PrepEvaluation", question.JobOfferId, null,
                sw.ElapsedMilliseconds, false, ex.Message, cancellationToken);
            throw;
        }

        sw.Stop();
        var evaluationJson = NormalizeEvaluation(response.Text);

        attempt.EvaluationJson = evaluationJson;
        attempt.EvaluatedAt = DateTime.UtcNow;
        attempt.EvaluationProvider = GetAdditional(response, "provider");
        attempt.EvaluationModel = GetAdditional(response, "model") ?? response.ModelId;
        await _dbContext.SaveChangesAsync(cancellationToken);

        await AiExecutionLogger.LogAsync(
            _dbContext, "PrepEvaluation", question.JobOfferId, response,
            sw.ElapsedMilliseconds, true, null, cancellationToken);

        return attempt;
    }

    /// <summary>
    /// Valida a estrutura da rubrica e limita as notas a 0–5. JSON inválido
    /// ou sem dimensões é erro explícito, nunca gravado como avaliação.
    /// </summary>
    internal static string NormalizeEvaluation(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new InvalidOperationException("O avaliador retornou resposta vazia.");
        }

        var cleaned = raw.Trim();
        if (cleaned.StartsWith("```"))
        {
            cleaned = cleaned.Trim('`');
            if (cleaned.StartsWith("json", StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned[4..].Trim();
            }
        }

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(cleaned);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("O avaliador retornou JSON inválido.", ex);
        }

        var dimensoes = node?["dimensoes"] as JsonObject
            ?? throw new InvalidOperationException("Avaliação sem dimensões da rubrica.");

        foreach (var key in new[] { "fundamentacao", "estrutura", "especificidade", "concisao" })
        {
            if (dimensoes[key] is not JsonObject dimensao)
            {
                throw new InvalidOperationException($"Avaliação sem a dimensão '{key}'.");
            }

            var nota = dimensao["nota"]?.GetValue<decimal>() ?? 0m;
            dimensao["nota"] = Math.Clamp(nota, 0m, 5m);
        }

        return node!.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    private static string? GetAdditional(ChatResponse response, string key) =>
        response.AdditionalProperties is not null &&
        response.AdditionalProperties.TryGetValue(key, out var value)
            ? value?.ToString()
            : null;
}
