using SATAxis.Application.Auth;
using SATAxis.Api.Security;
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
[Route("api/sod")]
[ResourcePermission(SoDViolationPermissions.Read)]
public sealed class SoDController : ControllerBase
{
    private readonly ISoDService _service;
    public SoDController(
        ISoDService service
    )
    {
        _service = service;
    }
    [HttpPost("scan")]
    [ResourcePermission(SoDViolationPermissions.Scan)]
    public async Task<IActionResult> Scan(
        [FromBody] RunSoDScanRequest request,
        CancellationToken ct
    )
    {
        return Ok(await _service.RunScanAsync(request, ct));
    }
}
