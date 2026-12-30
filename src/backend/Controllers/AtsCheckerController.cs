using CareerPilot.Api.DTOs;
using CareerPilot.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace CareerPilot.Api.Controllers;

/// <summary>
/// Auditoria determinística de PDF externo (spec 001): upload multipart
/// em memória, nada persistido. Códigos de erro/check neutros de idioma
/// para o frontend traduzir (PT-br/EN-us).
/// </summary>
[ApiController]
[Route("api/ats-checker")]
public class AtsCheckerController(IAtsCheckerService atsCheckerService) : ControllerBase
{
    [HttpPost]
    [RequestSizeLimit(AtsPdfAuditor.MaxFileSizeBytes + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = AtsPdfAuditor.MaxFileSizeBytes + 1024 * 1024)]
    [ProducesResponseType(typeof(AtsCheckerReport), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Audit(
        IFormFile? file,
        [FromForm] int? jobId,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(new
            {
                error = "Envie um arquivo PDF para auditar.",
                code = "file_required"
            });
        }

        if (file.Length > AtsPdfAuditor.MaxFileSizeBytes)
        {
            return BadRequest(new
            {
                error = "O PDF excede o limite de 10 MB.",
                code = "file_too_large"
            });
        }

        using var memory = new MemoryStream();
        await file.CopyToAsync(memory, cancellationToken);

        try
        {
            var report = await atsCheckerService.AuditAsync(
                memory.ToArray(), jobId, cancellationToken);
            return Ok(report);
        }
        catch (AtsCheckerValidationException ex)
        {
            return BadRequest(new { error = ex.Message, code = ex.Code });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message, code = "job_not_found" });
        }
    }
}
