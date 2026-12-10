using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

using SATAxis.Api.Security;
using SATAxis.Application.Auth;
namespace SATAxis.Api.Controllers;

[ApiController]
[ResourcePermission(OrganizationUnitPermissions.Read)]
[Route("api/organizationtree")]
public sealed class OrganizationTreeController : ControllerBase
{
    private readonly IOrganizationTreeApplicationService _tree;
    public OrganizationTreeController(
        IOrganizationTreeApplicationService tree
    )
    {
        _tree = tree;
    }

    [HttpGet]
    [HttpGet("tree")]
    public async Task<IActionResult> Tree(
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _tree.TreeAsync(cancellationToken));
    }

    [HttpGet("detail")]
    [HttpGet("nodedetail")]
    public async Task<IActionResult> Detail(
        [FromQuery] string? sourceType,
        [FromQuery] Guid? id,
        [FromQuery] string? tab,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _tree.DetailAsync(sourceType, id, tab, cancellationToken));
    }

    [HttpGet("lookups")]
    public async Task<IActionResult> Lookups(
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _tree.LookupsAsync(cancellationToken));
    }

    [HttpPost("nodes")]
    [ResourcePermission(OrganizationUnitPermissions.Create)]
    public async Task<IActionResult> CreateNode(
        [FromBody] OrganizationNodeCommand request,
        CancellationToken cancellationToken
    )
    {
        try { return ToActionResult(await _tree.CreateNodeAsync(request, cancellationToken)); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPut("nodes")]
    [ResourcePermission(OrganizationUnitPermissions.Create, OrganizationUnitPermissions.UpdateAttributes, OrganizationUnitPermissions.Move, OrganizationUnitPermissions.Activate, OrganizationUnitPermissions.Deactivate, OrganizationUnitPermissions.AddPosition, OrganizationUnitPermissions.RemovePosition, OrganizationUnitPermissions.AddContextualLaborRole, OrganizationUnitPermissions.RemoveContextualLaborRole)]
    public async Task<IActionResult> UpdateNode(
        [FromBody] PutOrganizationTreeNodeRequest request,
        CancellationToken cancellationToken
    )
    {
        try { return ToActionResult(await _tree.UpdateNodeAsync(request.ToNodeCommand(), cancellationToken)); }
        catch (ResourceVersionConflictException error) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, error)); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpDelete("nodes/{type}/{id}")]
    [ResourcePermission(OrganizationUnitPermissions.Delete)]
    public async Task<IActionResult> DeleteNode(
        string type,
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            return ToActionResult(await _tree.DeleteNodeAsync(type, id, cancellationToken, reason));
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    private ObjectResult ToActionResult(
        UseCaseResponse response
    )
    {
        return StatusCode((int)response.Status, response.Value);
    }
}
