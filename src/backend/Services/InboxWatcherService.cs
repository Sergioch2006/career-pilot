using System.Text.Json;
using CareerPilot.Api.DTOs;
using CareerPilot.Api.Options;
using Microsoft.Extensions.Options;

namespace CareerPilot.Api.Services;

/// <summary>
/// Observa a pasta inbox da integração: cada arquivo .json é um lote
/// ImportJobsRequest. Processado vai para inbox/processed, malformado para
/// inbox/quarantine com o erro ao lado. Polling simples (sem
/// FileSystemWatcher): após restart, arquivos que ficaram no inbox são
/// reprocessados — a importação é idempotente por ExternalId.
/// </summary>
public class InboxWatcherService : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IntegrationOptions _options;
    private readonly ILogger<InboxWatcherService> _logger;

    public InboxWatcherService(
        IServiceScopeFactory scopeFactory,
        IOptions<IntegrationOptions> options,
        ILogger<InboxWatcherService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var inboxDir = _options.ResolveInboxPath();
        Directory.CreateDirectory(inboxDir);
        Directory.CreateDirectory(_options.ResolveOutboxPath());
        _logger.LogInformation("Inbox da integração em {InboxDir}", inboxDir);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(inboxDir, "*.json").OrderBy(f => f))
                {
                    await ProcessFileAsync(file, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Erro no ciclo do watcher do inbox");
            }

            await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, _options.PollSeconds)), stoppingToken);
        }
    }

    public async Task ProcessFileAsync(string filePath, CancellationToken cancellationToken)
    {
        var inboxDir = Path.GetDirectoryName(filePath)!;
        try
        {
            var json = await File.ReadAllTextAsync(filePath, cancellationToken);
            var request = JsonSerializer.Deserialize<ImportJobsRequest>(json, JsonOptions)
                ?? throw new InvalidOperationException("Arquivo de inbox vazio ou inválido.");
            if (request.Items is null || request.Items.Count == 0)
            {
                throw new InvalidOperationException("Arquivo de inbox sem itens.");
            }

            using var scope = _scopeFactory.CreateScope();
            var importService = scope.ServiceProvider.GetRequiredService<IJobImportService>();
            var response = await importService.ImportAsync(request, cancellationToken);

            _logger.LogInformation(
                "Inbox {File}: {Summary}",
                Path.GetFileName(filePath),
                string.Join(", ", response.Results.Select(r => $"{r.ExternalId}={r.Status}")));

            MoveTo(filePath, Path.Combine(inboxDir, "processed"));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Arquivo de inbox em quarentena: {File}", filePath);
            var quarantined = MoveTo(filePath, Path.Combine(inboxDir, "quarantine"));
            if (quarantined is not null)
            {
                await File.WriteAllTextAsync(
                    quarantined + ".error.txt", ex.Message, cancellationToken);
            }
        }
    }

    private static string? MoveTo(string filePath, string targetDir)
    {
        try
        {
            Directory.CreateDirectory(targetDir);
            var target = Path.Combine(
                targetDir,
                $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Path.GetFileName(filePath)}");
            File.Move(filePath, target, overwrite: true);
            return target;
        }
        catch (IOException)
        {
            // Arquivo ainda sendo escrito/removido: tenta no próximo ciclo.
            return null;
        }
    }
}
