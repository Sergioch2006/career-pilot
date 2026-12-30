using CareerPilot.Api.Data;
using CareerPilot.Api.Extensions;
using CareerPilot.Api.Helpers;
using CareerPilot.Api.Services;
using CareerPilot.Api.Telemetry;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);

// Local-first de verdade: sem autenticação nos endpoints, o backend só pode
// escutar em loopback. UseUrls aqui sobrescreve launchSettings e
// ASPNETCORE_URLS para nenhum ambiente expor a API na rede local por engano.
// Para expor fora do loopback, implemente autenticação antes.
builder.WebHost.UseUrls("http://127.0.0.1:5050");

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Data Source=careerpilot.db";

builder.Services.AddDbContext<CareerPilotDbContext>(options =>
    options.UseSqlite(connectionString));

builder.Services.AddHttpClient("McpResearch", client =>
{
    client.Timeout = TimeSpan.FromSeconds(15);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("CareerPilotLocal/1.0");
})
// Pesquisa acionada pelo LLM a partir de texto não confiável: o handler só
// conecta em endereços públicos (anti-SSRF, inclusive redirect/rebinding).
.ConfigurePrimaryHttpMessageHandler(PublicUrlGuard.CreateHttpHandler)
.AddStandardResilienceHandler();

builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService(CareerPilotTelemetry.ServiceName))
    .WithTracing(tracing => tracing
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddSource(CareerPilotTelemetry.SourceName)
        .AddConsoleExporter())
    .WithMetrics(metrics => metrics
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddMeter(CareerPilotTelemetry.SourceName));

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IRequestLanguageProvider, RequestLanguageProvider>();
builder.Services.AddAgnosticAi(builder.Configuration);
builder.Services.AddScoped<ITextExtractionService, TextExtractionService>();
builder.Services.AddScoped<IProfileContactExtractor, ProfileContactExtractor>();
builder.Services.AddScoped<IMcpResearchService, McpResearchService>();
builder.Services.AddScoped<IProfileInterviewerService, ProfileInterviewerService>();
builder.Services.AddScoped<IJobFitAnalyzerService, JobFitAnalyzerService>();
builder.Services.AddScoped<IInterviewPdfService, InterviewPdfService>();
builder.Services.AddScoped<IAtsResumeService, AtsResumeService>();
builder.Services.AddScoped<IAtsCheckerService, AtsCheckerService>();
builder.Services.AddScoped<ICoverLetterService, CoverLetterService>();
builder.Services.Configure<CareerPilot.Api.Options.AtsBudgetOptions>(
    builder.Configuration.GetSection(CareerPilot.Api.Options.AtsBudgetOptions.SectionName));
builder.Services.Configure<CareerPilot.Api.Options.RuntimeOptions>(
    builder.Configuration.GetSection(CareerPilot.Api.Options.RuntimeOptions.SectionName));
builder.Services.Configure<CareerPilot.Api.Options.DecisionOptions>(
    builder.Configuration.GetSection(CareerPilot.Api.Options.DecisionOptions.SectionName));
// Decisão local consultiva (Kev): timeout próprio no provider; sem Kev,
// degrada para fallback sem afetar DeepSeek/Qwen nem bloquear fluxo algum.
builder.Services.AddHttpClient<CareerPilot.Api.Services.IDecisionProvider, CareerPilot.Api.Services.KevDecisionProvider>(
    client => client.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddScoped<CareerPilot.Api.Services.IEvidenceAdvisoryService, CareerPilot.Api.Services.EvidenceAdvisoryService>();
builder.Services.Configure<CareerPilot.Api.Options.GpuOptions>(
    builder.Configuration.GetSection(CareerPilot.Api.Options.GpuOptions.SectionName));
// Orquestrador sequencial de GPU: Kev e Magnitude nunca residentes juntos;
// sobe sob demanda, para por idle, nunca mata processo manual.
builder.Services.AddSingleton<CareerPilot.Api.Services.ILocalProcessControl, CareerPilot.Api.Services.LocalProcessControl>();
builder.Services.AddSingleton<CareerPilot.Api.Services.IGpuOrchestrator, CareerPilot.Api.Services.GpuOrchestrator>();
builder.Services.AddHostedService<CareerPilot.Api.Services.GpuIdleStopService>();
builder.Services.Configure<CareerPilot.Api.Options.IntegrationOptions>(
    builder.Configuration.GetSection("Integration"));
builder.Services.AddScoped<IJobImportService, JobImportService>();
builder.Services.AddScoped<IPrepEvaluationService, PrepEvaluationService>();
builder.Services.AddScoped<IPrepQuestionGenerationService, PrepQuestionGenerationService>();
builder.Services.AddHostedService<InboxWatcherService>();
builder.Services.AddSingleton<JobReanalysisQueue>();
builder.Services.AddSingleton<IJobReanalysisQueue>(sp => sp.GetRequiredService<JobReanalysisQueue>());
builder.Services.AddHostedService<JobReanalysisWorker>();
builder.Services.AddControllers();
builder.Services.AddCors(options =>
{
    options.AddPolicy("LocalFrontend", policy =>
    {
        policy.WithOrigins("http://localhost:5173", "http://127.0.0.1:5173")
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

var app = builder.Build();

// Schema somente via EF Migrations (Fase 2). Bancos criados antes das
// migrations (EnsureCreated + DDL manual) recebem baseline da
// InitialCreate para a migração preservar os dados existentes.
using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<CareerPilotDbContext>();
    await BaselinePreMigrationsDatabaseAsync(dbContext);
    await dbContext.Database.MigrateAsync();
    await dbContext.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = ON;");
    // Plano de Estudos: seed idempotente por slug, preserva status do usuário.
    await StudyPlanSeed.EnsureSeededAsync(dbContext);
}

app.UseCors("LocalFrontend");
app.MapControllers();

app.Run();

static async Task BaselinePreMigrationsDatabaseAsync(CareerPilotDbContext dbContext)
{
    var connection = dbContext.Database.GetDbConnection();
    if (connection.State != System.Data.ConnectionState.Open)
    {
        await connection.OpenAsync();
    }

    async Task<bool> TableExistsAsync(string table)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name;";
        var param = cmd.CreateParameter();
        param.ParameterName = "$name";
        param.Value = table;
        cmd.Parameters.Add(param);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync()) > 0;
    }

    // Banco novo: MigrateAsync cria tudo do zero, sem baseline.
    if (!await TableExistsAsync("JobOffers"))
    {
        return;
    }

    await dbContext.Database.ExecuteSqlRawAsync("""
        CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
            "MigrationId" TEXT NOT NULL CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY,
            "ProductVersion" TEXT NOT NULL
        );
        """);

    // Banco pré-migrations já tem o schema da InitialCreate: registra a
    // baseline para o MigrateAsync aplicar só as migrations seguintes.
    await dbContext.Database.ExecuteSqlRawAsync("""
        INSERT OR IGNORE INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
        VALUES ('20261227153304_InitialCreate', '10.0.0');
        """);
}

// Expoe o Program para os testes de contrato HTTP (WebApplicationFactory).
public partial class Program { }

