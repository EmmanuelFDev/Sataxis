using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/reports/views")]
[ResourcePermission(ReportCenterPermissions.Read)]
[EnableRateLimiting("reportviews")]
public sealed class ReportViewsController(IReportViewService views) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] ReportViewRequest request, CancellationToken ct)
    {
        try
        {
            var result = await views.RequestViewAsync(request, ct);
            return AcceptedAtAction(nameof(Status), new { requestId = result.RequestId }, result);
        }
        catch (ReportViewCapacityException exception)
        {
            return StatusCode(StatusCodes.Status429TooManyRequests, new { message = exception.Message });
        }
        catch (ReportDefinitionExecutionBlockedException exception)
        {
            return Conflict(new { code = exception.Code, message = exception.Message, exception.DeletionTaskId });
        }
    }

    [HttpGet("{requestId}")]
    public async Task<IActionResult> Status(Guid requestId, CancellationToken ct)
    {
        try
        {
            var result = await views.FindViewAsync(requestId, ct);
            return result is null ? NotFound() : Ok(result);
        }
        catch (ReportDefinitionExecutionBlockedException exception)
        {
            return Conflict(new { code = exception.Code, message = exception.Message, exception.DeletionTaskId });
        }
    }

    [HttpDelete("{requestId}")]
    public async Task<IActionResult> Cancel(Guid requestId, CancellationToken ct)
    {
        await views.CancelViewAsync(requestId, ct);
        return NoContent();
    }
}
