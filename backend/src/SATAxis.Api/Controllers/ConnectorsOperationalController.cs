using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.OpenApi;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/connectors")]
[Authorize]
public sealed class ConnectorsOperationalController : ControllerBase
{
    private readonly IConnectorConsoleApplicationService _connectors;
    private readonly ITechnicalCatalogLifecycleService _lifecycle;

    public ConnectorsOperationalController(
        IConnectorConsoleApplicationService connectors,
        ITechnicalCatalogLifecycleService lifecycle
    )
    {
        _connectors = connectors;
        _lifecycle = lifecycle;
    }

    [HttpGet("operationallist")]
    [ResourcePermission(ConnectorPermissions.Read)]
    public async Task<IActionResult> OperationalList(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 500,
        CancellationToken cancellationToken = default
    )
    {
        return Ok(await _connectors.GetOperationalListAsync(page, pageSize, cancellationToken));
    }

    [HttpGet("{id}/operationaldetail")]
    [ResourcePermission(ConnectorPermissions.Read)]
    public async Task<IActionResult> OperationalDetail(Guid id, CancellationToken cancellationToken)
    {
        var detail = await _connectors.GetOperationalDetailAsync(id, cancellationToken);
        return detail is null ? NotFound() : Ok(detail);
    }

    [HttpGet("governedstates")]
    [ResourcePermission(ConnectorPermissions.Read)]
    public async Task<ActionResult<IReadOnlyList<GovernedEntityStateDto>>> GovernedStates(
        CancellationToken cancellationToken = default)
    {
        return Ok(await _connectors.GetGovernedStatesAsync(cancellationToken));
    }

    [HttpPost("create")]
    [ResourcePermission(ConnectorPermissions.Read)]
    [ResourcePermission(ConnectorPermissions.Create)]
    public async Task<IActionResult> Create(
        [FromBody] JsonElement payload,
        CancellationToken cancellationToken
    )
    {
        PublicIdentifierInputValidator.RejectNumericEntityIdentifiers(payload);
        return ToActionResult(await _connectors.CreateAsync(payload, cancellationToken));
    }

    [HttpGet("catalog")]
    [ResourcePermission(ConnectorPermissions.Read, TechnicalConnectionPermissions.Read)]
    public IActionResult Catalog()
    {
        return Ok(_connectors.GetCatalog());
    }

    [HttpPost("{id}/update")]
    [HttpPut("{id}")]
    [ResourcePermission(ConnectorPermissions.Read)]
    [ResourcePermission(ConnectorPermissions.Create, ConnectorPermissions.UpdateAttributes, ConnectorPermissions.Activate, ConnectorPermissions.Deactivate, ConnectorPermissions.ConfigureOperations)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] PutConnectorRequest payload,
        CancellationToken cancellationToken
    )
    {
        if (await _lifecycle.ValidateConnectorMutationAsync(id, cancellationToken) is { } blocked)
        {
            return ToActionResult(blocked);
        }
        return ToActionResult(await _connectors.UpdateAsync(id, payload, cancellationToken));
    }

    [HttpPatch("{id}")]
    [ResourcePermission(ConnectorPermissions.Read)]
    [PartialUpdateBody(typeof(PutConnectorRequest))]
    [ResourcePermission(ConnectorPermissions.Create, ConnectorPermissions.UpdateAttributes, ConnectorPermissions.Activate, ConnectorPermissions.Deactivate, ConnectorPermissions.ConfigureOperations)]
    public async Task<IActionResult> Patch(Guid id, [FromBody] JsonElement payload, CancellationToken cancellationToken)
    {
        if (await _lifecycle.ValidateConnectorMutationAsync(id, cancellationToken) is { } blocked) return ToActionResult(blocked);
        return ToActionResult(await _connectors.PatchAsync(id, payload, cancellationToken));
    }

    [HttpPost("{id}/delete")]
    [ResourcePermission(ConnectorPermissions.Read)]
    [ResourcePermission(ConnectorPermissions.Delete)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            return ToActionResult(await _lifecycle.DeleteConnectorAsync(id, cancellationToken, reason));
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpGet("{id}/runs")]
    [ResourcePermission(ConnectorPermissions.Read)]
    [ResourcePermission(ConnectorPermissions.ReadExecutionDetails)]
    public async Task<IActionResult> Runs(
        Guid id,
        CancellationToken cancellationToken,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        [FromQuery(Name = "status")] string[]? statuses = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null
    )
    {
        IReadOnlyDictionary<string, string>? filters = statuses is { Length: > 0 }
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["status"] = string.Join(',', statuses)
            }
            : null;
        return Ok(await _connectors.GetRunsAsync(
            id,
            new PagedRequest(page, pageSize, Search: search, SortBy: sortBy, SortDir: sortDir, Filters: filters),
            cancellationToken));
    }

    [HttpGet("{id}/format")]
    [ResourcePermission(ConnectorPermissions.Read)]
    [ResourcePermission(ConnectorPermissions.PreviewData)]
    public async Task<IActionResult> Format(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _connectors.GetFormatAsync(id, cancellationToken));
    }

    [HttpPost("{id}/preview")]
    [ResourcePermission(ConnectorPermissions.Read)]
    [ResourcePermission(ConnectorPermissions.PreviewData)]
    public async Task<IActionResult> Preview(
        Guid id,
        [FromBody] JsonElement? payload,
        CancellationToken cancellationToken
    )
    {
        if (payload.HasValue)
        {
            PublicIdentifierInputValidator.RejectNumericEntityIdentifiers(payload.Value);
        }
        if (await _lifecycle.ValidateConnectorMutationAsync(id, cancellationToken) is { } blocked)
        {
            return ToActionResult(blocked);
        }
        return ToActionResult(await _connectors.PreviewAsync(id, payload, cancellationToken));
    }

    private ObjectResult ToActionResult(
        UseCaseResponse response
    )
    {
        return StatusCode((int)response.Status, response.Value);
    }

}
