using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.OpenApi;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/technicalconnections")]
[ResourcePermission(TechnicalConnectionPermissions.Read)]
public sealed class TechnicalConnectionsController
    : DynamicCrudController<TechnicalConnection, TechnicalConnectionDynamicQueryDto>
{
    private readonly ITechnicalConnectionConsoleApplicationService _connections;
    private readonly ITechnicalCatalogLifecycleService _lifecycle;

    public TechnicalConnectionsController(
        ICrudService<TechnicalConnection> crud,
        IDynamicEntityQueryService<TechnicalConnection> dynamicQueries,
        ITechnicalConnectionConsoleApplicationService connections,
        ITechnicalCatalogLifecycleService lifecycle
    )
        : base(crud, dynamicQueries)
    {
        _connections = connections;
        _lifecycle = lifecycle;
    }

    [HttpGet("operationallist")]
    public async Task<IActionResult> OperationalList(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 500,
        CancellationToken cancellationToken = default
    )
    {
        return Ok(await _connections.GetOperationalListAsync(page, pageSize, cancellationToken));
    }

    [HttpGet("{id}/operationaldetail")]
    public async Task<IActionResult> OperationalDetail(Guid id, CancellationToken cancellationToken)
    {
        var detail = await _connections.GetOperationalDetailAsync(id, cancellationToken);
        return detail is null ? NotFound() : Ok(detail);
    }

    [HttpGet("governedstates")]
    public async Task<ActionResult<IReadOnlyList<GovernedEntityStateDto>>> GovernedStates(
        CancellationToken cancellationToken = default)
    {
        return Ok(await _connections.GetGovernedStatesAsync(cancellationToken));
    }

    [HttpPost("create")]
    [ResourcePermission(TechnicalConnectionPermissions.Create)]
    public async Task<IActionResult> Create(
        [FromBody] JsonElement payload,
        CancellationToken cancellationToken
    )
    {
        PublicIdentifierInputValidator.RejectNumericEntityIdentifiers(payload);
        return ToActionResult(await _connections.CreateAsync(payload, cancellationToken));
    }

    [NonAction]
    public override Task<ActionResult<TechnicalConnection>> Create(
        TechnicalConnection entity,
        CancellationToken cancellationToken
    )
    {
        return base.Create(entity, cancellationToken);
    }

    [HttpPost("{id}/update")]
    [HttpPut("{id}")]
    [ResourcePermission(TechnicalConnectionPermissions.Create, TechnicalConnectionPermissions.UpdateAttributes, TechnicalConnectionPermissions.Activate, TechnicalConnectionPermissions.Deactivate, TechnicalConnectionPermissions.RotateCredentials)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] PutTechnicalConnectionRequest payload,
        CancellationToken cancellationToken
    )
    {
        if (await _lifecycle.ValidateTechnicalConnectionMutationAsync(id, cancellationToken) is { } blocked)
        {
            return ToActionResult(blocked);
        }
        return ToActionResult(await _connections.UpdateAsync(id, payload, cancellationToken));
    }

    [HttpPatch("{id}")]
    [PartialUpdateBody(typeof(PutTechnicalConnectionRequest))]
    [ResourcePermission(TechnicalConnectionPermissions.Create, TechnicalConnectionPermissions.UpdateAttributes, TechnicalConnectionPermissions.Activate, TechnicalConnectionPermissions.Deactivate, TechnicalConnectionPermissions.RotateCredentials)]
    public async Task<IActionResult> Patch(Guid id, [FromBody] JsonElement payload, CancellationToken cancellationToken)
    {
        if (await _lifecycle.ValidateTechnicalConnectionMutationAsync(id, cancellationToken) is { } blocked) return ToActionResult(blocked);
        return ToActionResult(await _connections.PatchAsync(id, payload, cancellationToken));
    }

    [HttpPost("{id}/credentials")]
    [ResourcePermission(TechnicalConnectionPermissions.RotateCredentials)]
    public async Task<IActionResult> ReplaceCredentials(Guid id, [FromBody] ReplaceTechnicalConnectionCredentialsRequest request, CancellationToken cancellationToken)
    {
        if (await _lifecycle.ValidateTechnicalConnectionMutationAsync(id, cancellationToken) is { } blocked) return ToActionResult(blocked);
        return ToActionResult(await _connections.ReplaceCredentialsAsync(id, request, cancellationToken));
    }

    [NonAction]
    public override Task<ActionResult<TechnicalConnection>> Update(
        Guid id,
        TechnicalConnection entity,
        CancellationToken cancellationToken
    )
    {
        return base.Update(id, entity, cancellationToken);
    }

    [NonAction]
    public override Task<ActionResult<TechnicalConnection>> UpdateViaPost(
        Guid id,
        TechnicalConnection entity,
        CancellationToken cancellationToken
    )
    {
        return base.UpdateViaPost(id, entity, cancellationToken);
    }

    [HttpDelete("{id}")]
    [ResourcePermission(TechnicalConnectionPermissions.Delete)]
    public override async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            return ToActionResult(await _lifecycle.DeleteTechnicalConnectionAsync(id, cancellationToken, reason));
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("{id}/delete")]
    [ResourcePermission(TechnicalConnectionPermissions.Delete)]
    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return Delete(id, cancellationToken);
    }

    private ObjectResult ToActionResult(
        UseCaseResponse response
    )
    {
        return StatusCode((int)response.Status, response.Value);
    }
}
