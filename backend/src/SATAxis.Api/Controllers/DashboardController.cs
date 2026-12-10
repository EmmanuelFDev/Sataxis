using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/dashboard")]
[ResourcePermission(DashboardPermissions.ReadInventories)]
public sealed class DashboardController : ControllerBase
{
    private readonly IDashboardMetricsService _metrics;

    public DashboardController(
        IDashboardMetricsService metrics
    )
    {
        _metrics = metrics;
    }

    [HttpGet("initial")]
    public async Task<IActionResult> Initial(
        [FromServices] IResourcePermissionEvaluator permissions, CancellationToken cancellationToken
    )
    {
        await permissions.RequireAsync(DashboardSourcePermissions.Inventory, cancellationToken);
        return Ok(await _metrics.GetInitialDashboardAsync(cancellationToken));
    }
}
