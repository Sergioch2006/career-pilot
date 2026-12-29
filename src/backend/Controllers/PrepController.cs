using CareerPilot.Api.Data;
using CareerPilot.Api.DTOs;
using CareerPilot.Api.Models;
using CareerPilot.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CareerPilot.Api.Controllers;

/// <summary>
/// Módulo de preparação para entrevista (Fase 6). Isolado do fluxo
/// principal: nada aqui escreve em perfil, ProfileQA, match ou ATS.
/// A importação das ProfileQA é cópia de leitura, com dedupe por origem.
/// </summary>
[ApiController]
[Route("api/prep")]
public class PrepController : ControllerBase
{
    private static readonly string[] ValidStatuses = ["Pendente", "Respondida", "Arquivada"];

    private readonly CareerPilotDbContext _dbContext;
    private readonly IPrepEvaluationService _evaluationService;
    private readonly IPrepQuestionGenerationService _questionGenerationService;

    public PrepController(
        CareerPilotDbContext dbContext,
        IPrepEvaluationService evaluationService,
        IPrepQuestionGenerationService questionGenerationService)
    {
        _dbContext = dbContext;
        _evaluationService = evaluationService;
        _questionGenerationService = questionGenerationService;
    }

    [HttpGet("questions")]
    public async Task<IActionResult> ListQuestions(CancellationToken cancellationToken)
    {
        var questions = await _dbContext.PrepQuestions
            .AsNoTracking()
            .Include(q => q.Attempts)
            .Include(q => q.JobOffer)
            .OrderBy(q => q.Status == "Arquivada")
            .ThenByDescending(q => q.CreatedAt)
            .ToListAsync(cancellationToken);

        return Ok(questions.Select(ToResponse));
    }

    [HttpPost("questions")]
    public async Task<IActionResult> CreateQuestion(
        [FromBody] CreatePrepQuestionRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Question))
        {
            return BadRequest(new { error = "A pergunta é obrigatória." });
        }

        var question = new PrepQuestion
        {
            Question = request.Question.Trim(),
            Topic = TrimOrNull(request.Topic),
            Source = "manual",
            Language = request.Language is "en-US" ? "en-US" : "pt-BR",
            Status = "Pendente",
            CreatedAt = DateTime.UtcNow
        };
        _dbContext.PrepQuestions.Add(question);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(question));
    }

    [HttpPatch("questions/{id:int}")]
    public async Task<IActionResult> UpdateQuestion(
        int id,
        [FromBody] UpdatePrepQuestionRequest request,
        CancellationToken cancellationToken)
    {
        if (!ValidStatuses.Contains(request.Status))
        {
            return BadRequest(new { error = $"Status inválido: {request.Status}" });
        }

        var question = await _dbContext.PrepQuestions
            .Include(q => q.Attempts)
            .Include(q => q.JobOffer)
            .FirstOrDefaultAsync(q => q.Id == id, cancellationToken);
        if (question is null) return NotFound();

        question.Status = request.Status;
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(question));
    }

    [HttpPost("questions/{id:int}/attempts")]
    public async Task<IActionResult> CreateAttempt(
        int id,
        [FromBody] CreatePrepAttemptRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Answer))
        {
            return BadRequest(new { error = "A resposta é obrigatória." });
        }

        var question = await _dbContext.PrepQuestions
            .Include(q => q.Attempts)
            .Include(q => q.JobOffer)
            .FirstOrDefaultAsync(q => q.Id == id, cancellationToken);
        if (question is null) return NotFound();

        question.Attempts.Add(new PrepAttempt
        {
            Answer = request.Answer.Trim(),
            SubmittedAt = DateTime.UtcNow
        });
        if (question.Status == "Pendente")
        {
            question.Status = "Respondida";
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(question));
    }

    /// <summary>
    /// Avalia uma tentativa por rubrica (chamada de IA explícita, com
    /// telemetria própria). Escreve só na tentativa avaliada.
    /// </summary>
    [HttpPost("attempts/{id:int}/evaluate")]
    public async Task<IActionResult> EvaluateAttempt(
        int id,
        CancellationToken cancellationToken)
    {
        try
        {
            var attempt = await _evaluationService.EvaluateAsync(id, cancellationToken);
            var question = await _dbContext.PrepQuestions
                .AsNoTracking()
                .Include(q => q.Attempts)
                .Include(q => q.JobOffer)
                .FirstAsync(q => q.Id == attempt.PrepQuestionId, cancellationToken);
            return Ok(ToResponse(question));
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>
    /// Propõe promover o texto de uma tentativa para o perfil. Propor não
    /// escreve nada fora do módulo; só a aprovação escreve.
    /// </summary>
    [HttpPost("attempts/{id:int}/promote")]
    public async Task<IActionResult> ProposePromotion(
        int id,
        [FromBody] CreatePrepPromotionRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.ProposedText))
        {
            return BadRequest(new { error = "O texto proposto é obrigatório." });
        }

        var attempt = await _dbContext.PrepAttempts
            .Include(a => a.PrepQuestion)
            .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (attempt is null) return NotFound();

        var promotion = new PrepPromotion
        {
            PrepAttemptId = attempt.Id,
            ProposedText = request.ProposedText.Trim(),
            AlsoSaveAsMilestone = request.AlsoSaveAsMilestone,
            MilestoneTitle = string.IsNullOrWhiteSpace(request.MilestoneTitle) ? null : request.MilestoneTitle.Trim(),
            MilestoneTags = string.IsNullOrWhiteSpace(request.MilestoneTags) ? null : request.MilestoneTags.Trim(),
            Target = "ProfileQA",
            Status = "Proposta",
            CreatedAt = DateTime.UtcNow
        };
        _dbContext.PrepPromotions.Add(promotion);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Ok(ToPromotionResponse(promotion, attempt.PrepQuestion!.Question));
    }

    [HttpGet("promotions")]
    public async Task<IActionResult> ListPromotions(CancellationToken cancellationToken)
    {
        var promotions = await _dbContext.PrepPromotions
            .AsNoTracking()
            .Include(p => p.PrepAttempt!).ThenInclude(a => a.PrepQuestion)
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync(cancellationToken);
        return Ok(promotions.Select(p =>
            ToPromotionResponse(p, p.PrepAttempt!.PrepQuestion!.Question)));
    }

    /// <summary>
    /// Aprova a promoção: cria uma ProfileQA respondida nova no perfil ativo
    /// e registra o id aplicado. Aprovar de novo não escreve outra vez.
    /// </summary>
    [HttpPost("promotions/{id:int}/approve")]
    public async Task<IActionResult> ApprovePromotion(
        int id,
        CancellationToken cancellationToken)
    {
        var promotion = await _dbContext.PrepPromotions
            .Include(p => p.PrepAttempt!).ThenInclude(a => a.PrepQuestion)
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (promotion is null) return NotFound();
        if (promotion.Status != "Proposta")
        {
            return BadRequest(new { error = $"Promoção já decidida: {promotion.Status}." });
        }

        var profile = await ActiveProfileResolver.GetActiveAsync(_dbContext, cancellationToken);
        if (profile is null)
        {
            return BadRequest(new { error = "Nenhum perfil ativo para receber a promoção." });
        }

        var question = promotion.PrepAttempt!.PrepQuestion!;
        var profileQa = new ProfileQA
        {
            UserProfileId = profile.Id,
            Question = question.Question,
            Answer = promotion.ProposedText,
            Category = "prep-promotion",
            CreatedAt = DateTime.UtcNow,
            AnsweredAt = DateTime.UtcNow
        };
        _dbContext.ProfileQAs.Add(profileQa);
        await _dbContext.SaveChangesAsync(cancellationToken);

        if (promotion.AlsoSaveAsMilestone)
        {
            // Aprendizado derivado da promoção: título/tags do gap quando não
            // editados, para o ranking por vaga casar com requisitos futuros.
            var milestone = new ProjectMilestone
            {
                Title = promotion.MilestoneTitle
                    ?? question.GapTopic
                    ?? question.Topic
                    ?? (question.Question.Length > 90 ? question.Question[..90] : question.Question),
                Description = promotion.ProposedText,
                Category = question.Topic ?? "Preparação",
                Tags = promotion.MilestoneTags
                    ?? string.Join(", ", new[] { question.GapTopic, question.Topic }
                        .Where(t => !string.IsNullOrWhiteSpace(t))),
                CreatedAt = DateTime.UtcNow
            };
            _dbContext.ProjectMilestones.Add(milestone);
            await _dbContext.SaveChangesAsync(cancellationToken);
            promotion.AppliedMilestoneId = milestone.Id;
        }

        promotion.Status = "Aprovada";
        promotion.DecidedAt = DateTime.UtcNow;
        promotion.AppliedProfileQaId = profileQa.Id;
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Ok(ToPromotionResponse(promotion, question.Question));
    }

    [HttpPost("promotions/{id:int}/reject")]
    public async Task<IActionResult> RejectPromotion(
        int id,
        CancellationToken cancellationToken)
    {
        var promotion = await _dbContext.PrepPromotions
            .Include(p => p.PrepAttempt!).ThenInclude(a => a.PrepQuestion)
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (promotion is null) return NotFound();
        if (promotion.Status != "Proposta")
        {
            return BadRequest(new { error = $"Promoção já decidida: {promotion.Status}." });
        }

        promotion.Status = "Recusada";
        promotion.DecidedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Ok(ToPromotionResponse(promotion, promotion.PrepAttempt!.PrepQuestion!.Question));
    }

    private static PrepPromotionResponse ToPromotionResponse(
        PrepPromotion promotion, string question) => new(
        promotion.Id,
        promotion.PrepAttemptId,
        question,
        promotion.ProposedText,
        promotion.Target,
        promotion.Status,
        promotion.CreatedAt,
        promotion.DecidedAt,
        promotion.AppliedProfileQaId,
        promotion.AlsoSaveAsMilestone,
        promotion.MilestoneTitle,
        promotion.MilestoneTags,
        promotion.AppliedMilestoneId);

    /// <summary>
    /// Simulado por vaga: gera perguntas dos gaps direto no módulo,
    /// sem gravar em ProfileQA.
    /// </summary>
    [HttpPost("questions/from-job/{jobId:int}")]
    public async Task<IActionResult> GenerateQuestionsFromJob(
        int jobId,
        CancellationToken cancellationToken)
    {
        try
        {
            var created = await _questionGenerationService.GenerateFromJobAsync(
                jobId, cancellationToken);
            var jobTitle = await _dbContext.JobOffers
                .AsNoTracking()
                .Where(j => j.Id == jobId)
                .Select(j => j.Title)
                .FirstOrDefaultAsync(cancellationToken);
            return Ok(created.Select(q =>
            {
                q.JobOffer = new JobOffer { Title = jobTitle ?? string.Empty };
                return ToResponse(q);
            }));
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>
    /// Copia as ProfileQA do perfil ativo para o módulo (pergunta respondida
    /// vira pergunta + primeira tentativa). Idempotente por SourceProfileQaId;
    /// as ProfileQA originais não são tocadas.
    /// </summary>
    [HttpPost("import-profile-qa")]
    public async Task<IActionResult> ImportProfileQa(CancellationToken cancellationToken)
    {
        var profile = await ActiveProfileResolver.GetActiveAsync(_dbContext, cancellationToken);
        if (profile is null)
        {
            return BadRequest(new { error = "Nenhum perfil ativo para importar." });
        }

        var qas = await _dbContext.ProfileQAs
            .AsNoTracking()
            .Where(q => q.UserProfileId == profile.Id)
            .OrderBy(q => q.Id)
            .ToListAsync(cancellationToken);
        var alreadyImported = await _dbContext.PrepQuestions
            .Where(q => q.SourceProfileQaId != null)
            .Select(q => q.SourceProfileQaId!.Value)
            .ToListAsync(cancellationToken);

        var imported = 0;
        var skipped = 0;
        foreach (var qa in qas)
        {
            if (alreadyImported.Contains(qa.Id))
            {
                skipped++;
                continue;
            }

            var question = new PrepQuestion
            {
                Question = qa.Question,
                Topic = qa.Category,
                Source = "profile-qa-import",
                SourceProfileQaId = qa.Id,
                Language = "pt-BR",
                Status = string.IsNullOrWhiteSpace(qa.Answer) ? "Pendente" : "Respondida",
                CreatedAt = DateTime.UtcNow
            };
            if (!string.IsNullOrWhiteSpace(qa.Answer))
            {
                question.Attempts.Add(new PrepAttempt
                {
                    Answer = qa.Answer,
                    SubmittedAt = qa.AnsweredAt ?? DateTime.UtcNow
                });
            }

            _dbContext.PrepQuestions.Add(question);
            imported++;
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
        return Ok(new ImportProfileQaResponse(imported, skipped));
    }

    private static PrepQuestionResponse ToResponse(PrepQuestion question) => new(
        question.Id,
        question.Question,
        question.Topic,
        question.Source,
        question.JobOfferId,
        question.JobOffer?.Title,
        question.GapTopic,
        question.Language,
        question.Status,
        question.CreatedAt,
        question.Attempts
            .OrderBy(a => a.SubmittedAt)
            .Select(a => new PrepAttemptResponse(
                a.Id, a.Answer, a.SubmittedAt, a.EvaluationJson,
                a.EvaluatedAt, a.EvaluationProvider, a.EvaluationModel))
            .ToList());

    private static string? TrimOrNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
