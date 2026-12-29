using System.Diagnostics;
using System.Text.Json;
using CareerPilot.Api.Data;
using CareerPilot.Api.Models;
using CareerPilot.Api.Telemetry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace CareerPilot.Api.Services;

public interface IPrepQuestionGenerationService
{
    Task<IReadOnlyList<PrepQuestion>> GenerateFromJobAsync(
        int jobId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Gera perguntas de prática a partir dos gaps de uma vaga, direto no
/// módulo de preparação (Fase 6.4, simulado por vaga). Diferente do botão
/// antigo da aba de vagas, nada é gravado em ProfileQA.
/// </summary>
public class PrepQuestionGenerationService : IPrepQuestionGenerationService
{
    private readonly CareerPilotDbContext _dbContext;
    private readonly IChatClient _chatClient;
    private readonly IGpuOrchestrator? _gpu;

    public PrepQuestionGenerationService(
        CareerPilotDbContext dbContext,
        IChatClient chatClient,
        IAiProviderFactory? providerFactory = null,
        IGpuOrchestrator? gpu = null)
    {
        _dbContext = dbContext;
        _chatClient = providerFactory?.GetClientForTask(Options.AiTaskType.ProfileInterviewer) ?? chatClient;
        _gpu = gpu;
    }

    public async Task<IReadOnlyList<PrepQuestion>> GenerateFromJobAsync(
        int jobId,
        CancellationToken cancellationToken = default)
    {
        var job = await _dbContext.JobOffers
            .AsNoTracking()
            .FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken)
            ?? throw new KeyNotFoundException($"Vaga {jobId} não encontrada.");

        var gaps = ExtractGaps(job.FitAnalysisJson);
        if (gaps.Count == 0)
        {
            throw new InvalidOperationException(
                "A vaga não tem gaps analisados. Rode a análise de match antes do simulado.");
        }

        var profile = await ActiveProfileResolver.GetActiveAsync(_dbContext, cancellationToken);
        var existing = await _dbContext.PrepQuestions
            .AsNoTracking()
            .Where(q => q.JobOfferId == jobId)
            .Select(q => q.Question)
            .ToListAsync(cancellationToken);

        var systemPrompt = """
            Você é um entrevistador técnico preparando um simulado. Gere EXATAMENTE 3 perguntas
            de entrevista mirando gaps diferentes da vaga, priorizando os de maior prioridade.
            Cada pergunta deve conectar a experiência real do candidato ao gap, sem induzir
            invenção de experiência. Não repita perguntas existentes.
            Retorne EXCLUSIVAMENTE JSON válido:
            { "perguntas": [ { "question": "...", "gap": "tópico curto do gap" } ] }
            """;
        var userPrompt = $"""
            ## Vaga
            {job.Title} — {job.Company}

            ## Gaps identificados na análise
            {string.Join("\n", gaps.Select(g => $"- {g}"))}

            ## Currículo do candidato (referência)
            {profile?.RawText ?? "Sem perfil ativo."}

            ## Perguntas já existentes no simulado desta vaga (não repetir)
            {(existing.Count == 0 ? "Nenhuma." : string.Join("\n", existing.Select(q => $"- {q}")))}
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
                _dbContext, "PrepQuestionsFromJob", job.Id, null,
                sw.ElapsedMilliseconds, false, ex.Message, cancellationToken);
            throw;
        }

        sw.Stop();
        var created = new List<PrepQuestion>();
        using var doc = JsonDocument.Parse(CleanJson(response.Text));
        if (doc.RootElement.TryGetProperty("perguntas", out var perguntas))
        {
            foreach (var item in perguntas.EnumerateArray())
            {
                var questionText = item.TryGetProperty("question", out var q)
                    ? q.GetString()?.Trim()
                    : null;
                if (string.IsNullOrWhiteSpace(questionText)) continue;
                if (existing.Contains(questionText)) continue;

                var gap = item.TryGetProperty("gap", out var g) ? g.GetString()?.Trim() : null;
                var question = new PrepQuestion
                {
                    Question = questionText,
                    Topic = job.Company,
                    Source = "job-gap",
                    JobOfferId = job.Id,
                    GapTopic = string.IsNullOrWhiteSpace(gap) ? null : gap[..Math.Min(gap.Length, 200)],
                    Language = "pt-BR",
                    Status = "Pendente",
                    CreatedAt = DateTime.UtcNow
                };
                _dbContext.PrepQuestions.Add(question);
                created.Add(question);
            }
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        await AiExecutionLogger.LogAsync(
            _dbContext, "PrepQuestionsFromJob", job.Id, response,
            sw.ElapsedMilliseconds, true, null, cancellationToken);
        return created;
    }

    internal static List<string> ExtractGaps(string? fitAnalysisJson)
    {
        var gaps = new List<string>();
        if (string.IsNullOrWhiteSpace(fitAnalysisJson)) return gaps;
        try
        {
            using var doc = JsonDocument.Parse(fitAnalysisJson);
            if (!doc.RootElement.TryGetProperty("gaps_e_estudos", out var gapsEl) ||
                gapsEl.ValueKind != JsonValueKind.Array)
            {
                return gaps;
            }

            foreach (var gap in gapsEl.EnumerateArray())
            {
                if (gap.ValueKind == JsonValueKind.String)
                {
                    gaps.Add(gap.GetString()!);
                    continue;
                }

                var parts = new[] { "gap", "descricao", "prioridade", "estudo_sugerido" }
                    .Where(name => gap.TryGetProperty(name, out var value) &&
                                   value.ValueKind == JsonValueKind.String)
                    .Select(name => $"{name}: {gap.GetProperty(name).GetString()}");
                var line = string.Join(" | ", parts);
                if (!string.IsNullOrWhiteSpace(line)) gaps.Add(line);
            }
        }
        catch (JsonException)
        {
            // Análise corrompida equivale a sem gaps: o chamador orienta reanalisar.
        }

        return gaps;
    }

    private static string CleanJson(string? raw)
    {
        var cleaned = (raw ?? string.Empty).Trim();
        if (cleaned.StartsWith("```"))
        {
            cleaned = cleaned.Trim('`');
            if (cleaned.StartsWith("json", StringComparison.OrdinalIgnoreCase))
            {
                cleaned = cleaned[4..].Trim();
            }
        }

        return cleaned;
    }
}
