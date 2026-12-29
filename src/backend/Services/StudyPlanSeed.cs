using CareerPilot.Api.Data;
using CareerPilot.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CareerPilot.Api.Services;

/// <summary>
/// Seed idempotente do Plano de Estudos (fonte: plano-estudos-gaps.md,
/// atualizado 2026-12-29 com a trilha FullCycle e a Claude Academy).
/// Chave estÃ¡vel = Slug: re-seed nÃ£o duplica tÃ³picos nem links e nunca
/// sobrescreve o Status editado pelo usuÃ¡rio; tÃ­tulo/gap/ordem acompanham
/// o catÃ¡logo. Links sÃ³ entram quando o plano os fornece.
/// </summary>
public static class StudyPlanSeed
{
    private sealed record SeedResource(string Title, string Url);
    private sealed record SeedTopic(
        string Slug,
        string Title,
        string GapDescription,
        string? PrepTopic,
        string InitialStatus,
        SeedResource[] Resources);

    private static string Yt(string id) => $"https://www.youtube.com/watch?v={id}";

    private static readonly SeedTopic[] Catalog =
    [
        new("kubernetes", "Kubernetes",
            "Gap recorrente em vagas de plataforma. Para quem jÃ¡ tem Docker; falta o operacional: deployments, services, config/secrets, probes e Helm bÃ¡sico. Trilha FullCycle.",
            "kubernetes", StudyTopicStatuses.NaoIniciado,
            [
                new("FullCycle â€” Iniciando com Kubernetes (1h34)", Yt("IeB9_PSGp6k")),
                new("FullCycle â€” Kubernetes do Zero a ProduÃ§Ã£o (2h05)", Yt("oxWEVQP5_Rg")),
            ]),
        new("terraform-iac", "Terraform / IaC",
            "Infraestrutura como cÃ³digo pedida junto de Kubernetes/plataforma. Foco: estado, mÃ³dulos, providers e Terraform na Azure atÃ© ambiente de produÃ§Ã£o. Trilha FullCycle.",
            "terraform-iac", StudyTopicStatuses.NaoIniciado,
            [
                new("FullCycle â€” O que Ã© Terraform? (8min)", Yt("t2hTtdCILXI")),
                new("FullCycle â€” IaC com Terraform (33min)", Yt("QhSG5DCp1W0")),
                new("FullCycle â€” Terraform do Zero na Azure (2h04)", Yt("Jc7j6Saon1I")),
                new("FullCycle â€” Ambiente de produÃ§Ã£o com Terraform (2h31)", Yt("omO6NWVncqM")),
            ]),
        new("kafka", "Kafka / streaming de eventos",
            "Recorrente em vagas de plataforma. Para quem jÃ¡ tem RabbitMQ/Azure Service Bus; estudar modelo de log, partiÃ§Ãµes, consumer groups, idempotÃªncia e exactly-once na prÃ¡tica.",
            "kafka", StudyTopicStatuses.NaoIniciado,
            [
                new("FullCycle â€” Kafka: o mÃ­nimo que vocÃª precisa saber (1h57)", Yt("E2SWb4rn2dY")),
                new("FullCycle â€” PartiÃ§Ãµes no Kafka (17min)", Yt("MFMiCkFYBGg")),
            ]),
        new("observabilidade", "Observabilidade",
            "OpenTelemetry, tracing distribuÃ­do, logs estruturados e mÃ©tricas (Prometheus/Grafana). Esperado em vagas sÃªnior de sistemas distribuÃ­dos.",
            "observabilidade", StudyTopicStatuses.NaoIniciado,
            [
                new("FullCycle â€” Observabilidade e OpenTelemetry na PrÃ¡tica (34min)", Yt("Y0gNpjHwx2M")),
                new("FullCycle â€” Prometheus + Grafana (15min)", Yt("qvwI3OHDovE")),
            ]),
        new("system-design", "System Design / Saga / Strangler",
            "Desenho de sistemas distribuÃ­dos falando (trade-offs), transaÃ§Ãµes distribuÃ­das com Saga (orquestraÃ§Ã£o x coreografia), dual write/Outbox e migraÃ§Ã£o incremental monolito para microsserviÃ§os com Strangler Fig + DDD. VÃ­deos do Renato Augusto jÃ¡ assistidos viram resposta de entrevista, com enquadramento honesto de estudo.",
            "system-design", StudyTopicStatuses.NaoIniciado,
            [
                new("Renato Augusto â€” OrquestraÃ§Ã£o e Coreografia de MicrosserviÃ§os / Saga (29:50)", Yt("wfcEM5GNOaE")),
                new("Renato Augusto â€” Dual Write e Outbox Pattern (24:52)", Yt("voeWcHeYzLI")),
                new("Renato Augusto â€” O que empresas cobram em entrevistas / Strangler Fig (25:38)", Yt("b_yP7fhGwK8")),
            ]),
        new("claude-academy", "Claude Academy (trilha de desenvolvedor)",
            "Trilha de desenvolvedor. Exemplos de cursos: Claude Code 101, Claude Code in action, Introduction to evals, Introduction to agent skills, Introduction to subagents, Building with the Claude API, Tool use, MCP introdutÃ³rio e avanÃ§ado. Regra: cada curso termina com aplicaÃ§Ã£o prÃ¡tica no mesmo dia ou no seguinte.",
            "claude-academy", StudyTopicStatuses.Estudando,
            [
                new("Claude Academy (cursos)", "https://academy.claude.com"),
                new("Claude Academy (roteiro)", "https://academy.claude.com"),
            ]),
        new("azure", "Azure (aprofundamento)",
            "Aprofundar serviÃ§os gerenciados: Entra ID, OAuth, Azure SQL e Service Bus. Restam App Service, Blob Storage, Key Vault e Application Insights (este Ãºltimo, estudo confirmado). CertificaÃ§Ã£o alvo atual: Azure AI Cloud Developer Associate (AI-200); a AZ-204 foi aposentada em 2026-07-31 e nÃ£o deve ser sugerida.",
            "azure", StudyTopicStatuses.NaoIniciado,
            []),
        new("postgresql", "PostgreSQL",
            "Recorrente em vagas backend. TransferÃªncia fÃ¡cil vindo de SQL Server/MySQL: focar diferenÃ§as (tipos, JSONB, Ã­ndices, EXPLAIN, transaÃ§Ãµes).",
            "postgresql", StudyTopicStatuses.NaoIniciado,
            []),
        new("testes-dotnet", "Testes automatizados em .NET",
            "AutomaÃ§Ã£o de testes em geral; o foco aqui Ã© a suÃ­te .NET: xUnit, testes de integraÃ§Ã£o com Testcontainers e Playwright como prÃ¡tica recente.",
            "testes-dotnet", StudyTopicStatuses.NaoIniciado,
            []),
        new("pagamentos-reconciliacao", "Pagamentos e reconciliaÃ§Ã£o",
            "DomÃ­nio de pagamentos: rotinas de pagamento, O2C, contas a pagar e fiscal. Conceitos a fechar: idempotÃªncia, ledger/partidas dobradas, conciliaÃ§Ã£o, chargeback e liquidaÃ§Ã£o. Gateways e motores de reconciliaÃ§Ã£o seguem estudo, nÃ£o produÃ§Ã£o.",
            "pagamentos-reconciliacao", StudyTopicStatuses.NaoIniciado,
            []),
        new("nextjs", "Next.js",
            "Para quem jÃ¡ tem React/TypeScript; estudar App Router, server components e data fetching.",
            "nextjs", StudyTopicStatuses.NaoIniciado,
            []),
        new("blazor", "Blazor",
            "Gap confirmado pelo usuÃ¡rio em 2026-12-16 (sem experiÃªncia); a vaga da empresa foi pulada por isso. Para quem domina C#/.NET, Ã© o gap mais rÃ¡pido de fechar.",
            "blazor", StudyTopicStatuses.NaoIniciado,
            []),
        new("python-fastapi", "Python + FastAPI",
            "Python como ferramenta ocasional. Aprofundar fluidez para entrevista tÃ©cnica e vagas de IA: async, tipagem, testes e APIs com FastAPI, sem alegar produÃ§Ã£o.",
            "python-fastapi", StudyTopicStatuses.NaoIniciado,
            []),
    ];

    public static IReadOnlyList<string> CatalogSlugs =>
        Catalog.Select(t => t.Slug).ToList();

    public static async Task EnsureSeededAsync(
        CareerPilotDbContext dbContext,
        CancellationToken cancellationToken = default)
    {
        var existing = await dbContext.StudyTopics
            .Include(t => t.Resources)
            .ToListAsync(cancellationToken);
        var bySlug = existing.ToDictionary(t => t.Slug, StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < Catalog.Length; i++)
        {
            var seed = Catalog[i];
            if (!bySlug.TryGetValue(seed.Slug, out var topic))
            {
                topic = new StudyTopic
                {
                    Slug = seed.Slug,
                    Title = seed.Title,
                    GapDescription = seed.GapDescription,
                    PrepTopic = seed.PrepTopic,
                    Status = seed.InitialStatus,
                    SortOrder = i,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow,
                };
                dbContext.StudyTopics.Add(topic);
            }
            else
            {
                // Re-seed atualiza o catÃ¡logo, mas preserva o Status do usuÃ¡rio.
                topic.Title = seed.Title;
                topic.GapDescription = seed.GapDescription;
                topic.PrepTopic = seed.PrepTopic;
                topic.SortOrder = i;
            }

            for (var r = 0; r < seed.Resources.Length; r++)
            {
                var seedResource = seed.Resources[r];
                var resource = topic.Resources.FirstOrDefault(
                    x => string.Equals(x.Url, seedResource.Url, StringComparison.OrdinalIgnoreCase));
                if (resource is null)
                {
                    topic.Resources.Add(new StudyResource
                    {
                        Title = seedResource.Title,
                        Url = seedResource.Url,
                        SortOrder = r,
                    });
                }
                else
                {
                    resource.Title = seedResource.Title;
                    resource.SortOrder = r;
                }
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}

