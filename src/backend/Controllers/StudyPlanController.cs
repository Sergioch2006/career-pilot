using CareerPilot.Api.Data;
using CareerPilot.Api.DTOs;
using CareerPilot.Api.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CareerPilot.Api.Controllers;

/// <summary>
/// Plano de Estudos dentro da Preparação: tópicos de gap com links, status
/// manual e progresso das perguntas vinculadas (PrepQuestion.Topic).
/// Isolado como o resto da Preparação: mudar status aqui não escreve em
/// perfil, ProfileQA, match ou ATS; a única ponte segue sendo a promoção
/// explícita existente.
/// </summary>
[ApiController]
[Route("api/prep/study-plan")]
public class StudyPlanController : ControllerBase
{
    private readonly CareerPilotDbContext _dbContext;

    public StudyPlanController(CareerPilotDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    [HttpGet]
    public async Task<IActionResult> ListTopics(CancellationToken cancellationToken)
    {
        var topics = await _dbContext.StudyTopics
            .AsNoTracking()
            .Include(t => t.Resources)
            .OrderBy(t => t.SortOrder)
            .ThenBy(t => t.Id)
            .ToListAsync(cancellationToken);

        var questions = await _dbContext.PrepQuestions
            .AsNoTracking()
            .Where(q => q.Topic != null && q.Status != "Arquivada")
            .Select(q => new
            {
                q.Topic,
                Answered = q.Attempts.Any(),
                Evaluated = q.Attempts.Any(a => a.EvaluationJson != null || a.EvaluatedAt != null),
            })
            .ToListAsync(cancellationToken);

        return Ok(topics.Select(topic => ToResponse(topic, questions
            .Where(q => topic.PrepTopic is not null
                && string.Equals(q.Topic?.Trim(), topic.PrepTopic, StringComparison.OrdinalIgnoreCase))
            .Select(q => (q.Answered, q.Evaluated))
            .ToList())));
    }

    [HttpPatch("{id:int}")]
    public async Task<IActionResult> UpdateStatus(
        int id,
        [FromBody] UpdateStudyTopicStatusRequest request,
        CancellationToken cancellationToken)
    {
        if (!StudyTopicStatuses.All.Contains(request.Status))
        {
            return BadRequest(new { error = $"Status inválido: {request.Status}" });
        }

        var topic = await _dbContext.StudyTopics
            .Include(t => t.Resources)
            .FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (topic is null) return NotFound();

        topic.Status = request.Status;
        topic.UpdatedAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(cancellationToken);

        var linked = topic.PrepTopic is null
            ? []
            : await _dbContext.PrepQuestions
                .AsNoTracking()
                .Where(q => q.Topic != null && q.Status != "Arquivada")
                .Select(q => new
                {
                    q.Topic,
                    Answered = q.Attempts.Any(),
                    Evaluated = q.Attempts.Any(a => a.EvaluationJson != null || a.EvaluatedAt != null),
                })
                .ToListAsync(cancellationToken);
        var progress = linked
            .Where(q => string.Equals(q.Topic?.Trim(), topic.PrepTopic, StringComparison.OrdinalIgnoreCase))
            .Select(q => (q.Answered, q.Evaluated))
            .ToList();
        return Ok(ToResponse(topic, progress));
    }

    private static StudyTopicResponse ToResponse(
        StudyTopic topic,
        IReadOnlyList<(bool Answered, bool Evaluated)> linkedQuestions)
    {
        var total = linkedQuestions.Count;
        var answered = linkedQuestions.Count(q => q.Answered);
        var evaluated = linkedQuestions.Count(q => q.Evaluated);
        return new StudyTopicResponse(
            topic.Id,
            topic.Slug,
            topic.Title,
            topic.GapDescription,
            topic.PrepTopic,
            topic.Status,
            topic.SortOrder,
            topic.Resources
                .OrderBy(r => r.SortOrder)
                .Select(r => new StudyResourceResponse(r.Id, r.Title, r.Url, r.SortOrder))
                .ToList(),
            total,
            answered,
            evaluated,
            total == 0 ? 0 : (int)Math.Round(answered * 100.0 / total));
    }
}
