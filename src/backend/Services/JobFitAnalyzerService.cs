using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using CareerPilot.Api.Data;
using CareerPilot.Api.DTOs;
using CareerPilot.Api.Helpers;
using CareerPilot.Api.Models;
using CareerPilot.Api.Telemetry;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace CareerPilot.Api.Services;

public interface IJobFitAnalyzerService
{
    Task<JobOfferAnalysisResponse> AnalyzeAndSaveAsync(
        AnalyzeJobOfferRequest request,
        CancellationToken cancellationToken = default);

    Task<JobOfferAnalysisResponse> GenerateRecruiterReplyAsync(
        int jobId,
        CancellationToken cancellationToken = default);

    Task ReanalyzeExistingAsync(
        int jobId,
        int profileId,
        CancellationToken cancellationToken = default);
}

public class JobFitAnalyzerService : IJobFitAnalyzerService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly CareerPilotDbContext _dbContext;
    private readonly IChatClient _chatClient;
    private readonly IMcpResearchService _mcpResearchService;
    private readonly IRequestLanguageProvider? _languageProvider;
    private readonly ILogger<JobFitAnalyzerService>? _logger;

    public JobFitAnalyzerService(
        CareerPilotDbContext dbContext,
        IChatClient chatClient,
        IMcpResearchService mcpResearchService,
        IRequestLanguageProvider? languageProvider = null,
        ILogger<JobFitAnalyzerService>? logger = null)
    {
        _dbContext = dbContext;
        _chatClient = chatClient;
        _mcpResearchService = mcpResearchService;
        _languageProvider = languageProvider;
        _logger = logger;
    }

    public async Task<JobOfferAnalysisResponse> AnalyzeAndSaveAsync(
        AnalyzeJobOfferRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Description) && string.IsNullOrWhiteSpace(request.Url))
        {
            throw new ArgumentException("Informe a descrição da vaga ou uma URL válida.");
        }

        var profile = await ActiveProfileResolver.ResolveAsync(_dbContext, request.ProfileId, cancellationToken);

        if (profile is null)
        {
            throw new InvalidOperationException("Nenhum perfil encontrado. Importe seu currículo antes de analisar uma vaga.");
        }

        var qaList = await _dbContext.ProfileQAs
            .AsNoTracking()
            .Where(q => q.UserProfileId == profile.Id && q.Answer != null)
            .OrderBy(q => q.Id)
            .Select(q => $"- [{q.Category ?? "geral"}] {q.Question} => {q.Answer}")
            .ToListAsync(cancellationToken);

        var qaSection = qaList.Count == 0
            ? "Nenhuma resposta adicional registrada em ProfileQA."
            : string.Join("\n", qaList);

        await using var mcpSession = await _mcpResearchService.CreateResearchSessionAsync(cancellationToken);

        var isEnglish = _languageProvider?.IsEnglish() ?? false;
        var analysisLanguage = isEnglish ? "ENGLISH (en-US)" : "PORTUGUESE (pt-BR)";

        var systemPrompt = $$"""
            Você é um especialista em recrutamento técnico seguindo a skill job-fit-analyzer.
            Passos obrigatórios:
            1. Leia a descrição da vaga (e se houver URL da vaga sem descrição completa, use a ferramenta de fetch para lê-la).
            2. Extraia: requisitos obrigatórios, desejáveis, stack, senioridade, modelo de trabalho e faixa salarial (se houver).
            3. Use as ferramentas MCP disponíveis (Fetch e Search) para:
               - Pesquisar o site oficial da empresa: missão, valores, produtos principais e tempo de mercado.
               - Pesquisar 3 a 5 vagas similares (mesmo cargo/stack) para identificar padrões de mercado e requisitos ocultos.
            4. Compare com o Perfil + ProfileQA do candidato e retorne EXCLUSIVAMENTE um JSON válido com esta estrutura.
            IDIOMA DA ANÁLISE: Escreva "justificativa", "pontos_fortes", "gaps_e_estudos", "dossie_empresa", "vagas_similares_padroes" e "requirements" no idioma {{analysisLanguage}}.
            {
              "title": "Título da vaga",
              "company": "Nome da empresa",
              "requirements": {
                "obrigatorios": ["..."],
                "desejaveis": ["..."],
                "stack": ["..."],
                "senioridade": "...",
                "modelo_trabalho": "...",
                "faixa_salarial": "..."
              },
              "match_score": 85,
              "justificativa": "...",
              "pontos_fortes": ["..."],
              "gaps_e_estudos": [
                { "topico": "...", "prioridade": "alta|media|baixa", "plano_estudo": "..." }
              ],
              "dossie_empresa": {
                "resumo": "...",
                "cultura_e_missao": "...",
                "ganchos_why_this_company": ["..."]
              },
              "vagas_similares_padroes": ["..."],
              "resposta_recrutador": "Uma única mensagem profissional, cordial e objetiva para responder ao recrutador, sem nomear o aplicativo/canal onde será colada"
            }
            REGRA DE CERTIFICAÇÕES: Nunca sugira o exame AZ-204 em "gaps_e_estudos": ele foi aposentado pela Microsoft em 31/07/2026. A certificação atual equivalente é o AI-200 (Azure AI Cloud Developer Associate).\n            REGRA DE IDIOMA PARA "resposta_recrutador":
            - Identifique o idioma predominante do texto original da descrição/mensagem da vaga (ex: Inglês, Português, Espanhol).
            - Escreva 100% da resposta (saudação, corpo e encerramento) exatamente no mesmo idioma predominante da descrição da vaga, ignorando o idioma da UI/análise ({{analysisLanguage}}).
            - Write the recruiter response strictly in the exact same language as the job description below.
            - Use tom profissional, educado e natural de chat, citando brevemente aderência com a vaga e disponibilidade para conversar.
            """;

        var userPrompt = $"""
            ## Dados da Vaga
            Título informado: {request.Title ?? "(extrair do conteúdo)"}
            Empresa informada: {request.Company ?? "(extrair do conteúdo)"}
            URL da vaga: {request.Url ?? "(não informada)"}
            Descrição da vaga:
            {request.Description ?? "(buscar via URL)"}

            ## Perfil do Candidato
            {profile.RawText}

            ## Respostas Complementares (ProfileQA)
            {qaSection}
            """;

        // Sem ferramentas de navegação: fetch é só o local protegido contra
        // SSRF (PublicUrlGuard) e search é a pesquisa externa configurada.
        var researchTools = mcpSession.Tools
            .Where(t => t.Name.Contains("search", StringComparison.OrdinalIgnoreCase) ||
                        t.Name.Contains("fetch", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var chatOptions = new ChatOptions
        {
            Tools = researchTools.Count > 0 ? researchTools : null,
            ResponseFormat = ChatResponseFormat.Json
        };

        var sw = Stopwatch.StartNew();
        ChatResponse response;
        try
        {
            try
            {
                response = await _chatClient.GetResponseAsync(
                    [
                        new ChatMessage(ChatRole.System, systemPrompt),
                        new ChatMessage(ChatRole.User, userPrompt)
                    ],
                    chatOptions,
                    cancellationToken);
            }
            catch (Exception ex) when (mcpSession.Tools.Count > 0)
            {
                _logger?.LogWarning(ex, "Chamada com Tools falhou; executando pesquisa direta MCP/Fetch/Search e reenviando sem Tools.");

                // Executa as ferramentas MCP/Fetch/Search diretamente e injeta o contexto pesquisado no prompt.
                var researchContext = await RunDirectResearchAsync(
                    mcpSession.Tools,
                    request,
                    cancellationToken);

                var enrichedUserPrompt = $"""
                    {userPrompt}

                    ## Dados Pesquisados via Ferramentas (Fetch & Search)
                    {researchContext}
                    """;

                response = await _chatClient.GetResponseAsync(
                    [
                        new ChatMessage(ChatRole.System, systemPrompt),
                        new ChatMessage(ChatRole.User, enrichedUserPrompt)
                    ],
                    new ChatOptions { ResponseFormat = ChatResponseFormat.Json },
                    cancellationToken);
            }
        }
        catch (Exception ex)
        {
            sw.Stop();
            await SaveExecutionLogAsync(null, null, sw.ElapsedMilliseconds, false, ex.Message, cancellationToken);
            throw;
        }

        sw.Stop();

        var (cleanedJson, parsed) = await ParseOrRepromptAnalysisAsync(response, cancellationToken);

        var resolvedTitle = !string.IsNullOrWhiteSpace(request.Title)
            ? request.Title.Trim()
            : (!string.IsNullOrWhiteSpace(parsed.Title) ? parsed.Title.Trim() : "Vaga sem título");

        var resolvedCompany = !string.IsNullOrWhiteSpace(request.Company)
            ? request.Company.Trim()
            : (!string.IsNullOrWhiteSpace(parsed.Company) ? parsed.Company.Trim() : "Empresa não identificada");

        var jobOffer = new JobOffer
        {
            UserProfileId = profile.Id,
            Title = resolvedTitle,
            Company = resolvedCompany,
            Url = string.IsNullOrWhiteSpace(request.Url) ? null : request.Url.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description)
                ? $"Importada via URL: {request.Url}"
                : request.Description.Trim(),
            RequirementsJson = parsed.Requirements?.GetRawText(),
            FitScore = ClampScore(parsed.MatchScore),
            FitAnalysisJson = cleanedJson,
            AnalysisStatus = "UpToDate",
            ExternalId = TrimOrNull(request.ExternalId),
            SourceMailbox = TrimOrNull(request.SourceMailbox),
            SourcePlatform = TrimOrNull(request.SourcePlatform),
            SourceMessageDate = request.SourceMessageDate,
            SourceSubject = TrimOrNull(request.SourceSubject),
            PipelineStatus = PipelineStatuses.Nova,
            WorkModel = TrimOrNull(request.WorkModel) ?? GetRequirementString(parsed.Requirements, "modelo_trabalho"),
            SeniorityLevel = TrimOrNull(request.SeniorityLevel) ?? GetRequirementString(parsed.Requirements, "senioridade"),
            ContractType = TrimOrNull(request.ContractType),
            JobLanguage = TrimOrNull(request.JobLanguage),
            TriageVerdict = TrimOrNull(request.TriageVerdict),
            TriageReason = TrimOrNull(request.TriageReason),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        _dbContext.JobOffers.Add(jobOffer);
        await _dbContext.SaveChangesAsync(cancellationToken);

        _dbContext.JobPipelineStatusHistories.Add(new JobPipelineStatusHistory
        {
            JobOfferId = jobOffer.Id,
            FromStatus = null,
            ToStatus = PipelineStatuses.Nova,
            Note = "Vaga criada",
            ChangedAt = DateTime.UtcNow
        });
        await _dbContext.SaveChangesAsync(cancellationToken);

        await SaveExecutionLogAsync(jobOffer.Id, response, sw.ElapsedMilliseconds, true, null, cancellationToken);

        using var analysisDoc = JsonDocument.Parse(cleanedJson);
        return new JobOfferAnalysisResponse(
            jobOffer.Id,
            jobOffer.Title,
            jobOffer.Company,
            jobOffer.Url,
            jobOffer.Description,
            jobOffer.FitScore,
            jobOffer.AnalysisStatus,
            jobOffer.UserProfileId,
            parsed.Requirements,
            analysisDoc.RootElement.Clone(),
            jobOffer.CreatedAt, profile.FullName,
            jobOffer.ExternalId, jobOffer.SourceMailbox, jobOffer.SourcePlatform,
            jobOffer.SourceMessageDate, jobOffer.SourceSubject, jobOffer.PipelineStatus,
            jobOffer.WorkModel, jobOffer.SeniorityLevel, jobOffer.ContractType,
            jobOffer.JobLanguage, jobOffer.TriageVerdict, jobOffer.TriageReason);
    }

    public async Task ReanalyzeExistingAsync(
        int jobId,
        int profileId,
        CancellationToken cancellationToken = default)
    {
        var job = await _dbContext.JobOffers.FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken);
        var profile = await _dbContext.UserProfiles.AsNoTracking().FirstOrDefaultAsync(p => p.Id == profileId, cancellationToken);
        if (job is null || profile is null)
        {
            return;
        }

        var qaList = await _dbContext.ProfileQAs
            .AsNoTracking()
            .Where(q => q.UserProfileId == profile.Id && q.Answer != null)
            .OrderBy(q => q.Id)
            .Select(q => $"- [{q.Category ?? "geral"}] {q.Question} => {q.Answer}")
            .ToListAsync(cancellationToken);

        var qaSection = qaList.Count == 0
            ? "Nenhuma resposta adicional registrada em ProfileQA."
            : string.Join("\n", qaList);

        var sw = Stopwatch.StartNew();
        var systemPrompt = """
            Você é um especialista em recrutamento técnico seguindo a skill job-fit-analyzer.
            Reavalie a compatibilidade entre a vaga abaixo e o currículo atualizado do candidato.
            Retorne EXCLUSIVAMENTE um JSON válido com a estrutura:
            {
              "title": "...",
              "company": "...",
              "requirements": {
                "obrigatorios": ["..."],
                "desejaveis": ["..."],
                "stack": ["..."],
                "senioridade": "...",
                "modelo_trabalho": "...",
                "faixa_salarial": "..."
              },
              "match_score": 85,
              "justificativa": "...",
              "pontos_fortes": ["..."],
              "gaps_e_estudos": [
                { "topico": "...", "prioridade": "alta|media|baixa", "plano_estudo": "..." }
              ],
              "dossie_empresa": {
                "resumo": "...",
                "cultura_e_missao": "...",
                "ganchos_why_this_company": ["..."]
              },
              "vagas_similares_padroes": ["..."],
              "resposta_recrutador": "Uma única mensagem profissional para o recrutador, sem nomear o aplicativo/canal"
            }
            REGRA DE CERTIFICAÇÕES: Nunca sugira o exame AZ-204 em "gaps_e_estudos": ele foi aposentado pela Microsoft em 31/07/2026. A certificação atual equivalente é o AI-200 (Azure AI Cloud Developer Associate).\n            REGRA DE IDIOMA PARA "resposta_recrutador":
            - Identifique o idioma predominante do texto original da descrição da vaga e escreva 100% da resposta (saudação, corpo e encerramento) exatamente no mesmo idioma da descrição da vaga, ignorando o idioma da UI.
            - Write the recruiter response strictly in the exact same language as the job description below.
            """;

        var userPrompt = $"""
            ## Vaga
            Cargo: {job.Title}
            Empresa: {job.Company}
            Descrição: {job.Description}

            ## Currículo Atualizado do Candidato
            {profile.RawText}

            ## Respostas Complementares (ProfileQA)
            {qaSection}
            """;

        var response = await _chatClient.GetResponseAsync(
            [
                new ChatMessage(ChatRole.System, systemPrompt),
                new ChatMessage(ChatRole.User, userPrompt)
            ],
            new ChatOptions { ResponseFormat = ChatResponseFormat.Json },
            cancellationToken);

        sw.Stop();

        var (cleanedJson, parsed) = await ParseOrRepromptAnalysisAsync(response, cancellationToken);

        job.UserProfileId = profile.Id;
        job.FitScore = ClampScore(parsed.MatchScore);
        job.RequirementsJson = parsed.Requirements?.GetRawText() ?? job.RequirementsJson;
        job.FitAnalysisJson = cleanedJson;
        job.AnalysisStatus = "UpToDate";
        job.UpdatedAt = DateTime.UtcNow;

        await _dbContext.SaveChangesAsync(cancellationToken);
        await SaveExecutionLogAsync(job.Id, response, sw.ElapsedMilliseconds, true, null, cancellationToken, "JobFitReanalysis");
    }

    public async Task<JobOfferAnalysisResponse> GenerateRecruiterReplyAsync(
        int jobId,
        CancellationToken cancellationToken = default)
    {
        var job = await _dbContext.JobOffers.FirstOrDefaultAsync(j => j.Id == jobId, cancellationToken)
            ?? throw new KeyNotFoundException($"Vaga {jobId} não encontrada.");

        // Resposta ao recrutador usa o perfil que analisou a vaga.
        var profile = await ActiveProfileResolver.ResolveAsync(_dbContext, job.UserProfileId, cancellationToken);

        var qaList = profile is null
            ? []
            : await _dbContext.ProfileQAs
                .AsNoTracking()
                .Where(q => q.UserProfileId == profile.Id && q.Answer != null)
                .OrderBy(q => q.Id)
                .Select(q => $"- [{q.Category ?? "geral"}] {q.Question} => {q.Answer}")
                .ToListAsync(cancellationToken);

        var systemPrompt = """
            You are a career assistant that drafts a single professional recruiter reply, without naming the app/channel where it will be pasted.
            MANDATORY LANGUAGE RULE:
            - Identify the predominant language of the original job description text below (e.g., English, Portuguese, Spanish, etc.).
            - Write 100% of the response (greeting, body, and closing) strictly in the exact same language as the job description below.
            - Completely ignore the UI language (pt-BR or en-US), Accept-Language, and the candidate's resume language.
            - Write the recruiter response strictly in the exact same language as the job description below.
            - Keep a professional, polite, and natural chat tone, briefly highlighting alignment with the role and availability to talk.
            Respond EXCLUSIVELY with valid JSON:
            {
              "resposta_recrutador": "Single professional, warm and direct message for the recruiter"
            }
            """;

        var userPrompt = $"""
            ## Job Offer
            Title: {job.Title}
            Company: {job.Company}
            Job Description:
            {job.Description}

            ## Candidate
            Name: {profile?.FullName ?? "Candidate"}
            Resume: {profile?.RawText ?? "(not provided)"}
            Additional Q&A: {(qaList.Count == 0 ? "(none)" : string.Join("\n", qaList))}
            """;

        var sw = System.Diagnostics.Stopwatch.StartNew();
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
        catch (Exception ex)
        {
            await SaveExecutionLogAsync(job.Id, null, sw.ElapsedMilliseconds, false, ex.Message, cancellationToken, "RecruiterReply");
            throw;
        }

        await SaveExecutionLogAsync(job.Id, response, sw.ElapsedMilliseconds, true, null, cancellationToken, "RecruiterReply");

        var cleanedReplyJson = JsonCleanupHelper.StripMarkdownCodeFence(response.Text ?? string.Empty);
        using var replyDoc = JsonDocument.Parse(cleanedReplyJson);

        var mergedAnalysis = MergeRecruiterReplyIntoAnalysis(job.FitAnalysisJson, replyDoc.RootElement);
        job.FitAnalysisJson = mergedAnalysis;
        job.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);

        JsonElement? requirements = null;
        if (!string.IsNullOrWhiteSpace(job.RequirementsJson))
        {
            using var reqDoc = JsonDocument.Parse(job.RequirementsJson);
            requirements = reqDoc.RootElement.Clone();
        }

        using var analysisDoc = JsonDocument.Parse(mergedAnalysis);
        return new JobOfferAnalysisResponse(
            job.Id,
            job.Title,
            job.Company,
            job.Url,
            job.Description,
            job.FitScore,
            job.AnalysisStatus,
            job.UserProfileId,
            requirements,
            analysisDoc.RootElement.Clone(),
            job.CreatedAt,
            profile?.FullName,
            job.ExternalId, job.SourceMailbox, job.SourcePlatform,
            job.SourceMessageDate, job.SourceSubject, job.PipelineStatus,
            job.WorkModel, job.SeniorityLevel, job.ContractType,
            job.JobLanguage, job.TriageVerdict, job.TriageReason);
    }

    private static decimal? ClampScore(decimal? score) =>
        score is null ? null : Math.Clamp(score.Value, 0m, 100m);

    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? GetRequirementString(JsonElement? requirements, string key)
    {
        if (requirements is { ValueKind: JsonValueKind.Object } req &&
            req.TryGetProperty(key, out var value) &&
            value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString();
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }

        return null;
    }

    private static string MergeRecruiterReplyIntoAnalysis(string? existingJson, JsonElement replyElement)
    {
        var dict = new Dictionary<string, object?>();
        if (!string.IsNullOrWhiteSpace(existingJson))
        {
            try
            {
                dict = JsonSerializer.Deserialize<Dictionary<string, object?>>(existingJson) ?? new();
            }
            catch
            {
                dict = new();
            }
        }

        // Formato novo: uma única resposta (string). Aceita também o
        // formato legado {linkedin, whatsapp} aproveitando o primeiro texto.
        string? replyText = null;
        if (replyElement.ValueKind == JsonValueKind.String)
        {
            replyText = replyElement.GetString();
        }
        else if (replyElement.ValueKind == JsonValueKind.Object)
        {
            foreach (var key in new[] { "resposta_recrutador", "linkedin", "whatsapp" })
            {
                if (replyElement.TryGetProperty(key, out var value) &&
                    value.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(value.GetString()))
                {
                    replyText = value.GetString();
                    break;
                }
            }
        }

        dict["resposta_recrutador"] = replyText ?? string.Empty;
        return JsonSerializer.Serialize(dict);
    }

    private Task SaveExecutionLogAsync(
        int? jobOfferId,
        ChatResponse? response,
        long latencyMs,
        bool success,
        string? errorMessage,
        CancellationToken cancellationToken,
        string operation = "JobFitAnalysis") =>
        AiExecutionLogger.LogAsync(
            _dbContext, operation, jobOfferId, response, latencyMs, success, errorMessage, cancellationToken);

    private async Task<(string CleanedJson, JobAnalysisAiPayload Payload)> ParseOrRepromptAnalysisAsync(
        ChatResponse response,
        CancellationToken cancellationToken)
    {
        var rawText = response.Text ?? string.Empty;
        var cleanedJson = JsonCleanupHelper.StripMarkdownCodeFence(rawText);

        try
        {
            var payload = JsonSerializer.Deserialize<JobAnalysisAiPayload>(cleanedJson, JsonOptions);
            if (payload is not null)
            {
                cleanedJson = RetiredCertificationGuard.ApplyToAnalysisJson(cleanedJson);
                payload = JsonSerializer.Deserialize<JobAnalysisAiPayload>(cleanedJson, JsonOptions) ?? payload;
                return (cleanedJson, payload);
            }
        }
        catch (JsonException ex)
        {
            var preview = rawText.Length > 400 ? rawText[..400] : rawText;
            _logger?.LogWarning(ex, "Falha ao desserializar JSON da análise de vaga. Trecho bruto: {RawPreview}", preview);
        }

        // Segunda tentativa pedindo exclusivamente JSON válido a partir da resposta anterior.
        try
        {
            var repairSw = System.Diagnostics.Stopwatch.StartNew();
            var repairResponse = await _chatClient.GetResponseAsync(
                [
                    new ChatMessage(ChatRole.System,
                        "Converta o conteúdo a seguir em um único objeto JSON válido com as chaves title, company, requirements, match_score, justificativa, pontos_fortes, gaps_e_estudos, dossie_empresa, vagas_similares_padroes e resposta_recrutador. Responda APENAS com JSON."),
                    new ChatMessage(ChatRole.User, rawText)
                ],
                new ChatOptions { ResponseFormat = ChatResponseFormat.Json },
                cancellationToken);

            await SaveExecutionLogAsync(null, repairResponse, repairSw.ElapsedMilliseconds, true, null, cancellationToken, "JobFitJsonRepair");

            var repairedJson = JsonCleanupHelper.StripMarkdownCodeFence(repairResponse.Text ?? string.Empty);
            var repairedPayload = JsonSerializer.Deserialize<JobAnalysisAiPayload>(repairedJson, JsonOptions);
            if (repairedPayload is not null)
            {
                repairedJson = RetiredCertificationGuard.ApplyToAnalysisJson(repairedJson);
                repairedPayload = JsonSerializer.Deserialize<JobAnalysisAiPayload>(repairedJson, JsonOptions) ?? repairedPayload;
                return (repairedJson, repairedPayload);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger?.LogError(ex, "Falha definitiva ao converter resposta da IA em JSON válido.");
        }

        throw new InvalidOperationException("A IA não retornou uma análise de vaga em JSON válido após sanitização.");
    }

    private static async Task<string> RunDirectResearchAsync(
        IList<AITool> tools,
        AnalyzeJobOfferRequest request,
        CancellationToken cancellationToken)
    {
        var sb = new System.Text.StringBuilder();
        var functions = tools.OfType<AIFunction>().ToList();

        var fetchTool = functions.FirstOrDefault(f =>
            f.Name.Contains("fetch", StringComparison.OrdinalIgnoreCase));
        var searchTool = functions.FirstOrDefault(f =>
            f.Name.Contains("search", StringComparison.OrdinalIgnoreCase));

        if (fetchTool is not null && !string.IsNullOrWhiteSpace(request.Url))
        {
            try
            {
                var fetchResult = await fetchTool.InvokeAsync(
                    new AIFunctionArguments(new Dictionary<string, object?> { ["url"] = request.Url }),
                    cancellationToken);
                sb.AppendLine($"### Conteúdo da URL da vaga ({request.Url}):");
                sb.AppendLine(fetchResult?.ToString());
            }
            catch
            {
                // Ignora erro pontual de fetch
            }
        }

        if (searchTool is not null)
        {
            var companyTerm = string.IsNullOrWhiteSpace(request.Company) ? request.Title : request.Company;
            if (!string.IsNullOrWhiteSpace(companyTerm))
            {
                try
                {
                    var companySearch = await searchTool.InvokeAsync(
                        new AIFunctionArguments(new Dictionary<string, object?>
                        {
                            ["query"] = $"{companyTerm} mission values products company"
                        }),
                        cancellationToken);
                    sb.AppendLine($"### Pesquisa sobre a empresa ({companyTerm}):");
                    sb.AppendLine(companySearch?.ToString());
                }
                catch
                {
                    // Ignora erro pontual de search
                }
            }

            if (!string.IsNullOrWhiteSpace(request.Title))
            {
                try
                {
                    var marketSearch = await searchTool.InvokeAsync(
                        new AIFunctionArguments(new Dictionary<string, object?>
                        {
                            ["query"] = $"{request.Title} job requirements skills"
                        }),
                        cancellationToken);
                    sb.AppendLine($"### Pesquisa de vagas similares ({request.Title}):");
                    sb.AppendLine(marketSearch?.ToString());
                }
                catch
                {
                    // Ignora erro pontual de search
                }
            }
        }

        return sb.Length == 0 ? "Nenhum dado adicional retornado pelas ferramentas." : sb.ToString();
    }

    private sealed class JobAnalysisAiPayload
    {
        public string? Title { get; set; }
        public string? Company { get; set; }
        public JsonElement? Requirements { get; set; }

        [JsonPropertyName("match_score")]
        public decimal? MatchScore { get; set; }
    }
}
