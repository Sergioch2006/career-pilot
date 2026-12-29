using System.Text.Json;
using CareerPilot.Api.Data;
using CareerPilot.Api.DTOs;
using CareerPilot.Api.Models;
using CareerPilot.Api.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CareerPilot.Api.Services;

public interface IJobImportService
{
    Task<ImportJobsResponse> ImportAsync(ImportJobsRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Importação em lote idempotente por ExternalId, sem LLM na importação.
/// Item malformado vai para quarentena (resultado por item, sem derrubar o
/// lote). Análise só das aprovadas, a partir da descrição completa já
/// entregue, contra o perfil ativo e sem rebuscar a vaga (pesquisa leve:
/// ReanalyzeExistingAsync não usa ferramentas MCP). Cada item processado
/// gera um JSON versionado no outbox.
/// </summary>
public class JobImportService : IJobImportService
{
    private static readonly JsonSerializerOptions OutboxJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly CareerPilotDbContext _dbContext;
    private readonly IJobFitAnalyzerService _analyzer;
    private readonly IAtsResumeService _atsResumeService;
    private readonly IntegrationOptions _options;
    private readonly ILogger<JobImportService>? _logger;

    public JobImportService(
        CareerPilotDbContext dbContext,
        IJobFitAnalyzerService analyzer,
        IAtsResumeService atsResumeService,
        IOptions<IntegrationOptions> options,
        ILogger<JobImportService>? logger = null)
    {
        _dbContext = dbContext;
        _analyzer = analyzer;
        _atsResumeService = atsResumeService;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<ImportJobsResponse> ImportAsync(
        ImportJobsRequest request,
        CancellationToken cancellationToken = default)
    {
        var results = new List<ImportJobResult>();
        foreach (var item in request.Items)
        {
            results.Add(await ImportItemAsync(item, request, cancellationToken));
        }

        return new ImportJobsResponse(1, results);
    }

    private async Task<ImportJobResult> ImportItemAsync(
        ImportJobItem item,
        ImportJobsRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = Validate(item);
        if (validationError is not null)
        {
            var quarantined = new ImportJobResult(item.ExternalId, "quarantined", null, validationError);
            await WriteOutboxAsync(item, null, quarantined, null, cancellationToken);
            return quarantined;
        }

        var externalId = item.ExternalId!.Trim();
        var job = await _dbContext.JobOffers
            .FirstOrDefaultAsync(j => j.ExternalId == externalId, cancellationToken);
        var isDuplicate = job is not null;

        if (job is null)
        {
            job = new JobOffer
            {
                Title = item.Title!.Trim(),
                Company = item.Company!.Trim(),
                Url = TrimOrNull(item.Url),
                Description = item.Description!.Trim(),
                ExternalId = externalId,
                SourceMailbox = TrimOrNull(item.SourceMailbox),
                SourcePlatform = TrimOrNull(item.SourcePlatform),
                SourceMessageDate = item.SourceMessageDate,
                SourceSubject = TrimOrNull(item.SourceSubject),
                PipelineStatus = PipelineStatuses.Nova,
                WorkModel = TrimOrNull(item.WorkModel),
                SeniorityLevel = TrimOrNull(item.SeniorityLevel),
                ContractType = TrimOrNull(item.ContractType),
                JobLanguage = TrimOrNull(item.JobLanguage),
                TriageVerdict = TrimOrNull(item.TriageVerdict),
                TriageReason = TrimOrNull(item.TriageReason),
                AnalysisStatus = "PendingAnalysis",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            };
            _dbContext.JobOffers.Add(job);
            await _dbContext.SaveChangesAsync(cancellationToken);

            _dbContext.JobPipelineStatusHistories.Add(new JobPipelineStatusHistory
            {
                JobOfferId = job.Id,
                FromStatus = null,
                ToStatus = PipelineStatuses.Nova,
                Note = "Importada via integração",
                ChangedAt = DateTime.UtcNow
            });
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        var shouldAnalyze = request.AnalyzeApproved && (item.Analyze ?? IsEligible(item.TriageVerdict));
        if (!shouldAnalyze || job.AnalysisStatus == "UpToDate")
        {
            var result = new ImportJobResult(
                externalId,
                isDuplicate ? "duplicate" : "created",
                job.Id,
                null,
                job.FitScore);
            await WriteOutboxAsync(item, job, result, null, cancellationToken);
            return result;
        }

        try
        {
            var profile = await ActiveProfileResolver.GetActiveAsync(_dbContext, cancellationToken)
                ?? throw new InvalidOperationException("Nenhum perfil ativo para analisar a vaga importada.");

            await _analyzer.ReanalyzeExistingAsync(job.Id, profile.Id, cancellationToken);
            await _dbContext.Entry(job).ReloadAsync(cancellationToken);

            string? atsPath = null;
            if (request.GenerateAts)
            {
                var output = await _atsResumeService.GenerateCustomAsync(
                    job.Id, null, "pdf", false, cancellationToken);
                atsPath = await WriteOutboxFileAsync(
                    $"{SafeFileName(externalId)}-ats.pdf", output.FileBytes!, cancellationToken);
            }

            var analyzed = new ImportJobResult(externalId, "analyzed", job.Id, null, job.FitScore, atsPath);
            await WriteOutboxAsync(item, job, analyzed, atsPath, cancellationToken);
            return analyzed;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogWarning(ex, "Falha ao analisar vaga importada {ExternalId}", externalId);
            job.AnalysisStatus = "Error";
            job.UpdatedAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync(cancellationToken);

            var error = new ImportJobResult(externalId, "error", job.Id, ex.Message, job.FitScore);
            await WriteOutboxAsync(item, job, error, null, cancellationToken);
            return error;
        }
    }

    private static string? Validate(ImportJobItem item)
    {
        if (string.IsNullOrWhiteSpace(item.ExternalId)) return "externalId é obrigatório.";
        if (item.ExternalId.Trim().Length > 200) return "externalId excede 200 caracteres.";
        if (string.IsNullOrWhiteSpace(item.Title)) return "title é obrigatório.";
        if (string.IsNullOrWhiteSpace(item.Company)) return "company é obrigatório.";
        if (string.IsNullOrWhiteSpace(item.Description)) return "description completa é obrigatória.";
        if (!string.IsNullOrWhiteSpace(item.Url) &&
            (!Uri.TryCreate(item.Url.Trim(), UriKind.Absolute, out var uri) ||
             (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)))
        {
            return "url deve ser http/https absoluta.";
        }

        return null;
    }

    private static bool IsEligible(string? triageVerdict) =>
        triageVerdict is not null &&
        triageVerdict.Contains("Eleg", StringComparison.OrdinalIgnoreCase) &&
        !triageVerdict.Contains("Ineleg", StringComparison.OrdinalIgnoreCase) &&
        !triageVerdict.Contains("Não eleg", StringComparison.OrdinalIgnoreCase) &&
        !triageVerdict.Contains("Nao eleg", StringComparison.OrdinalIgnoreCase);

    private async Task WriteOutboxAsync(
        ImportJobItem item,
        JobOffer? job,
        ImportJobResult result,
        string? atsPath,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(item.ExternalId))
        {
            return;
        }

        var payload = new
        {
            version = 1,
            externalId = item.ExternalId.Trim(),
            status = result.Status,
            jobId = job?.Id,
            title = job?.Title ?? item.Title,
            company = job?.Company ?? item.Company,
            url = job?.Url ?? item.Url,
            origin = new
            {
                mailbox = job?.SourceMailbox ?? item.SourceMailbox,
                platform = job?.SourcePlatform ?? item.SourcePlatform,
                messageDate = job?.SourceMessageDate ?? item.SourceMessageDate,
                subject = job?.SourceSubject ?? item.SourceSubject
            },
            pipelineStatus = job?.PipelineStatus,
            analysisStatus = job?.AnalysisStatus,
            fitScore = job?.FitScore,
            gaps = ExtractGaps(job?.FitAnalysisJson),
            atsPath,
            error = result.Error,
            updatedAt = DateTime.UtcNow
        };

        var json = JsonSerializer.Serialize(payload, OutboxJsonOptions);
        await WriteOutboxFileAsync(
            $"{SafeFileName(item.ExternalId.Trim())}.json",
            System.Text.Encoding.UTF8.GetBytes(json),
            cancellationToken);
    }

    private async Task<string> WriteOutboxFileAsync(
        string fileName,
        byte[] bytes,
        CancellationToken cancellationToken)
    {
        var outboxDir = _options.ResolveOutboxPath();
        Directory.CreateDirectory(outboxDir);
        var finalPath = Path.Combine(outboxDir, fileName);
        // Escrita atômica: grava em temporário no mesmo diretório e renomeia.
        var tempPath = Path.Combine(outboxDir, $".{fileName}.{Guid.NewGuid():N}.tmp");
        await File.WriteAllBytesAsync(tempPath, bytes, cancellationToken);
        File.Move(tempPath, finalPath, overwrite: true);
        return finalPath;
    }

    private static JsonElement? ExtractGaps(string? fitAnalysisJson)
    {
        if (string.IsNullOrWhiteSpace(fitAnalysisJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(fitAnalysisJson);
            return doc.RootElement.TryGetProperty("gaps_e_estudos", out var gaps)
                ? gaps.Clone()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static string SafeFileName(string externalId)
    {
        var chars = externalId.Select(c =>
            char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_').ToArray();
        var name = new string(chars).Trim('.');
        return name.Length == 0 ? "sem-id" : name;
    }

    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
