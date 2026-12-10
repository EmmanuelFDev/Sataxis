using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/certificationcampaigns/runs/{runId}/export")]
[ResourcePermission(CertificationCampaignRunPermissions.Read)]
[ResourcePermission(CertificationCampaignRunPermissions.ExportPdf)]
public sealed class CertificationPdfExportsController(ICertificationRunPdfExportService exports) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create(Guid runId, CertificationRunPdfRequest request, CancellationToken ct)
    {
        try
        {
            var result = await exports.RequestAsync(runId, request, ct);
            return result is null ? NotFound() : Accepted(result);
        }
        catch (ArgumentException exception) { return BadRequest(new { message = exception.Message }); }
        catch (InvalidOperationException exception) { return Conflict(new { message = exception.Message }); }
        catch (UnauthorizedAccessException exception) { return StatusCode(403, new { message = exception.Message }); }
    }

    [HttpGet("{requestId}")]
    public async Task<IActionResult> Status(Guid runId, Guid requestId, CancellationToken ct)
        => await exports.FindAsync(runId, requestId, ct) is { } result ? Ok(result) : NotFound();
}
