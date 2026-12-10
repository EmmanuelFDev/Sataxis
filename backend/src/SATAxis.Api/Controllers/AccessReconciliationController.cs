using SATAxis.Api.Security;
using SATAxis.Application.Auth;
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
[Route("api/accessreconciliation")]
[ResourcePermission(AccessReconciliationPermissions.Read)]
public sealed class AccessReconciliationController : ControllerBase
{
    private readonly IAccessReconciliationService _service;
    public AccessReconciliationController(
        IAccessReconciliationService service
    )
    {
        _service = service;
    }
    [HttpPost("run")]
    [ResourcePermission(AccessReconciliationPermissions.Run)]
    public async Task<IActionResult> Run(
        [FromBody] RunAccessReconciliationRequest request,
        CancellationToken ct
    )
    {
        if (request.SecurityMatrixId.HasValue || request.SecurityMatrixVersionId.HasValue)
            return NotFound();
        return Ok(await _service.RunAsync(request, ct));
    }
    [HttpGet("runs")] public async Task<IActionResult> Runs(
        CancellationToken ct
    )
    {
        return Ok(await _service.GetPublicRunsAsync(ct));
    }
    [HttpGet("runs/{id}")] public async Task<IActionResult> Run(
        Guid id,
        CancellationToken ct
    )
    {
        return (await _service.GetPublicRunAsync(id, ct)) is { } x ? Ok(x) : NotFound();
    }
    [HttpGet("runs/{id}/results")] public async Task<IActionResult> Results(
        Guid id,
        CancellationToken ct
    )
    {
        return Ok(await _service.GetPublicResultsAsync(id, ct));
    }
}
