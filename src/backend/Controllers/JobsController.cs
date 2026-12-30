using System.Text.Json;
using CareerPilot.Api.Data;
using CareerPilot.Api.DTOs;
using CareerPilot.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CareerPilot.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class JobsController : ControllerBase
{
    private readonly CareerPilotDbContext _dbContext;
    private readonly IJobFitAnalyzerService _jobFitAnalyzerService;
    private readonly IInterviewPdfService _interviewPdfService;
    private readonly IAtsResumeService _atsResumeService;
    private readonly IJobImportService _jobImportService;
    private readonly ICoverLetterService _coverLetterService;

    public JobsController(
        CareerPilotDbContext dbContext,
        IJobFitAnalyzerService jobFitAnalyzerService,
        IInterviewPdfService interviewPdfService,
        IAtsResumeService atsResumeService,
        IJobImportService jobImportService,
        ICoverLetterService coverLetterService)
    {
        _dbContext = dbContext;
        _jobFitAnalyzerService = jobFitAnalyzerService;
        _interviewPdfService = interviewPdfService;
        _atsResumeService = atsResumeService;
        _jobImportService = jobImportService;
        _coverLetterService = coverLetterService;
    }

    [HttpPost("import")]
    [ProducesResponseType(typeof(ImportJobsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Import(
        [FromBody] ImportJobsRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Items is null || request.Items.Count == 0)
        {
            return BadRequest(new { error = "Informe ao menos um item para importar." });
        }

        var result = await _jobImportService.ImportAsync(request, cancellationToken);
        return Ok(result);
    }

    [HttpPost("analyze")]
    [ProducesResponseType(typeof(JobOfferAnalysisResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Analyze(
        [FromBody] AnalyzeJobOfferRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _jobFitAnalyzerService.AnalyzeAndSaveAsync(request, cancellationToken);
            return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<JobOfferAnalysisResponse>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken)
    {
        var jobs = await _dbContext.JobOffers
            .AsNoTracking()
            .OrderByDescending(j => j.CreatedAt)
            .ToListAsync(cancellationToken);

        var profileNames = await _dbContext.UserProfiles
            .AsNoTracking()
            .ToDictionaryAsync(p => p.Id, p => p.FullName, cancellationToken);

        return Ok(jobs.Select(job => MapToResponse(
            job,
            job.UserProfileId.HasValue && profileNames.TryGetValue(job.UserProfileId.Value, out var name)
                ? name
                : null)));
    }

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(JobOfferAnalysisResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(int id, CancellationToken cancellationToken)
    {
        var job = await _dbContext.JobOffers
            .AsNoTracking()
            .FirstOrDefaultAsync(j => j.Id == id, cancellationToken);

        if (job is null)
        {
            return NotFound(new { error = $"Vaga {id} não encontrada." });
        }

        var profileName = job.UserProfileId.HasValue
            ? await _dbContext.UserProfiles
                .AsNoTracking()
                .Where(p => p.Id == job.UserProfileId.Value)
                .Select(p => p.FullName)
                .FirstOrDefaultAsync(cancellationToken)
            : null;

        return Ok(MapToResponse(job, profileName));
    }

    [HttpGet("{id:int}/pdf")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DownloadInterviewPdf(int id, CancellationToken cancellationToken)
    {
        try
        {
            var (pdfBytes, fileName) = await _interviewPdfService.GenerateInterviewGuidePdfAsync(id, cancellationToken);
            return File(pdfBytes, "application/pdf", fileName);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
    }

    [HttpPost("{id:int}/resume")]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GenerateAtsResume(int id, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _atsResumeService.GenerateAndSaveAsync(id, cancellationToken);
            return CreatedAtAction(
                nameof(DownloadAtsResumePdf),
                new { id },
                new
                {
                    fileName = result.FileName,
                    savedPath = result.SavedPath,
                    sizeBytes = result.PdfBytes.Length
                });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpGet("{id:int}/resume/pdf")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DownloadAtsResumePdf(int id, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _atsResumeService.GenerateAndSaveAsync(id, cancellationToken);
            return File(result.PdfBytes, "application/pdf", result.FileName);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("{id:int}/ats-resume")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GenerateCustomAtsResume(
        int id,
        [FromBody] GenerateAtsResumeRequest? request,
        CancellationToken cancellationToken)
    {
        try
        {
            var format = request?.Format ?? "preview";
            var output = await _atsResumeService.GenerateCustomAsync(
                id,
                request?.MilestoneIds,
                format,
                request?.ForceRegenerate ?? false,
                cancellationToken);

            if (output.Format == "preview")
            {
                return Ok(new
                {
                    fileName = output.FileName,
                    language = output.Language,
                    html = output.Html,
                    fromCache = output.FromCache,
                    generatedAt = output.GeneratedAt,
                    coverage = output.Coverage
                });
            }

            var contentType = output.Format == "docx"
                ? "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
                : "application/pdf";

            return File(output.FileBytes!, contentType, output.FileName);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPost("{id:int}/reply")]
    [ProducesResponseType(typeof(JobOfferAnalysisResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GenerateRecruiterReply(int id, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _jobFitAnalyzerService.GenerateRecruiterReplyAsync(id, cancellationToken);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
    }

    // Carta de apresentação da vaga (spec 002): gera, persiste em
    // FitAnalysisJson.carta_apresentacao e retorna texto editável.
    // Nada é enviado para fora.
    [HttpPost("{id:int}/cover-letter")]
    [ProducesResponseType(typeof(CoverLetterResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GenerateCoverLetter(int id, CancellationToken cancellationToken)
    {
        try
        {
            var result = await _coverLetterService.GenerateAsync(id, cancellationToken);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    [HttpPatch("{id:int}/pipeline-status")]
    [ProducesResponseType(typeof(JobOfferAnalysisResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdatePipelineStatus(
        int id,
        [FromBody] UpdatePipelineStatusRequest request,
        CancellationToken cancellationToken)
    {
        if (!Models.PipelineStatuses.IsValid(request.Status))
        {
            return BadRequest(new
            {
                error = $"Status inválido: '{request.Status}'. Válidos: {string.Join(", ", Models.PipelineStatuses.All)}."
            });
        }

        var job = await _dbContext.JobOffers
            .FirstOrDefaultAsync(j => j.Id == id, cancellationToken);
        if (job is null)
        {
            return NotFound(new { error = $"Vaga {id} não encontrada." });
        }

        if (job.PipelineStatus != request.Status)
        {
            _dbContext.JobPipelineStatusHistories.Add(new Models.JobPipelineStatusHistory
            {
                JobOfferId = job.Id,
                FromStatus = job.PipelineStatus,
                ToStatus = request.Status,
                Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
                ChangedAt = DateTime.UtcNow
            });
            job.PipelineStatus = request.Status;
            job.UpdatedAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync(cancellationToken);
        }

        var profileName = job.UserProfileId.HasValue
            ? await _dbContext.UserProfiles
                .AsNoTracking()
                .Where(p => p.Id == job.UserProfileId.Value)
                .Select(p => p.FullName)
                .FirstOrDefaultAsync(cancellationToken)
            : null;

        return Ok(MapToResponse(job, profileName));
    }

    [HttpGet("{id:int}/pipeline-history")]
    [ProducesResponseType(typeof(IEnumerable<JobPipelineStatusHistoryResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPipelineHistory(int id, CancellationToken cancellationToken)
    {
        var exists = await _dbContext.JobOffers.AnyAsync(j => j.Id == id, cancellationToken);
        if (!exists)
        {
            return NotFound(new { error = $"Vaga {id} não encontrada." });
        }

        var history = await _dbContext.JobPipelineStatusHistories
            .AsNoTracking()
            .Where(h => h.JobOfferId == id)
            .OrderBy(h => h.ChangedAt)
            .ThenBy(h => h.Id)
            .Select(h => new JobPipelineStatusHistoryResponse(
                h.Id, h.JobOfferId, h.FromStatus, h.ToStatus, h.Note, h.ChangedAt))
            .ToListAsync(cancellationToken);

        return Ok(history);
    }

    private static JobOfferAnalysisResponse MapToResponse(Models.JobOffer job, string? userProfileName = null)
    {
        JsonElement? requirements = null;
        if (!string.IsNullOrWhiteSpace(job.RequirementsJson))
        {
            using var doc = JsonDocument.Parse(job.RequirementsJson);
            requirements = doc.RootElement.Clone();
        }

        JsonElement? fitAnalysis = null;
        if (!string.IsNullOrWhiteSpace(job.FitAnalysisJson))
        {
            using var doc = JsonDocument.Parse(job.FitAnalysisJson);
            fitAnalysis = doc.RootElement.Clone();
        }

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
            fitAnalysis,
            job.CreatedAt,
            userProfileName,
            job.ExternalId, job.SourceMailbox, job.SourcePlatform,
            job.SourceMessageDate, job.SourceSubject, job.PipelineStatus,
            job.WorkModel, job.SeniorityLevel, job.ContractType,
            job.JobLanguage, job.TriageVerdict, job.TriageReason);
    }
}

