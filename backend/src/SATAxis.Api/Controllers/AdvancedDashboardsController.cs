using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Serialization;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/advanceddashboards")]
[ResourcePermission(DashboardPermissions.ReadAdvanced)]
public sealed class AdvancedDashboardsController : ControllerBase
{
    private readonly IAdvancedDashboardService _service;
    public AdvancedDashboardsController(
        IAdvancedDashboardService service
    )
    {
        _service = service;
    }
    [HttpGet("{code}")] public async Task<IActionResult> Get(
        string code, [FromServices] IResourcePermissionEvaluator permissions,
        CancellationToken ct
    )
    {
        await permissions.RequireAsync(DashboardSourcePermissions.Advanced, ct);
        return Ok(await _service.GetDashboardAsync(code, ct));
    }
}
