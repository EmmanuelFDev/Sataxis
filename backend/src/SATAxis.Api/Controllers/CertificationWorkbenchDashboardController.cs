using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Dashboard;

namespace SATAxis.Api.Controllers;

/// <summary>
/// Expone el tablero ejecutivo utilizado por la mesa de trabajo de certificación.
/// </summary>
[ApiController]
[ResourcePermission(DashboardPermissions.ReadExecutive)]
[Route("api/certificationworkbench/dashboard")]
public sealed class CertificationWorkbenchDashboardController : ControllerBase
{
    private readonly IExecutiveDashboardQueryService _dashboard;

    public CertificationWorkbenchDashboardController(
        IExecutiveDashboardQueryService dashboard
    )
    {
        _dashboard = dashboard;
    }

    [HttpGet]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<IActionResult> GetDashboard(
        [FromQuery] string? range,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromServices] IResourcePermissionEvaluator permissions,
        CancellationToken cancellationToken
    )
    {
        Response.Headers.CacheControl = "no-store, no-cache, max-age=0";
        Response.Headers.Pragma = "no-cache";
        Response.Headers.Expires = "0";
        await permissions.RequireAsync(DashboardSourcePermissions.Executive, cancellationToken);
        return Ok(await _dashboard.GetAsync(range, from, to, cancellationToken));
    }
}
