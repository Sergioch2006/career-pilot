namespace CareerPilot.Api.Options;

/// <summary>
/// Pastas da integração Muse ↔ CareerPilot. Padrão: inbox/outbox na raiz
/// do repositório (dois níveis acima de src/backend). Quem escreve no inbox
/// deve gravar em arquivo temporário e renomear para .json (escrita
/// atômica); o watcher ignora qualquer outra extensão.
/// </summary>
public class IntegrationOptions
{
    public string? InboxPath { get; set; }
    public string? OutboxPath { get; set; }
    public int PollSeconds { get; set; } = 5;

    public string ResolveInboxPath() => Resolve(InboxPath, "inbox");
    public string ResolveOutboxPath() => Resolve(OutboxPath, "outbox");

    private static string Resolve(string? configured, string folderName)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        // bin/Debug/net10.0 -> sobe até a raiz do repo quando rodando do build;
        // via `dotnet run` o BaseDirectory é src/backend/bin/Debug/net10.0.
        return Path.Combine(repoRoot, folderName);
    }
}
