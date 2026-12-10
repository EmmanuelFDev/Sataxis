using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using SATAxis.Api.Services;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[NonController]
[ApiController]
[Route("api/matrixgroups")]
[ResourcePermission(MatrixGroupPermissions.Read)]
public sealed class MatrixGroupsController : DynamicEntityQueryController<MatrixGroup, MatrixGroupDynamicQueryDto>
{
    private readonly GovernedOperationsRealtimeNotifier? _realtime;
    private readonly IMatrixGroupManagementService _groups;
    private readonly JsonSerializerOptions _jsonOptions;

    public MatrixGroupsController(
        ICrudService<MatrixGroup> crud,
        IMatrixGroupManagementService groups,
        IDynamicEntityQueryService<MatrixGroup> dynamicQueries,
        IOptions<JsonOptions>? jsonOptions = null,
        GovernedOperationsRealtimeNotifier? realtime = null
    ) : base(crud, dynamicQueries)
    {
        _realtime = realtime;
        _groups = groups;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<MatrixGroupResponse>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        var result = await _groups.SearchDefinitionsAsync(new PagedRequest(page, pageSize, search, sortBy, sortDir), cancellationToken);
        return Ok(result);
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<MatrixGroupResponse>> Get(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var entity = await _groups.GetDefinitionAsync(id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }
        return Ok(entity);
    }

    [HttpPost]
    [ResourcePermission(MatrixGroupPermissions.Create)]
    public async Task<ActionResult<MatrixGroupResponse>> Create(
        [FromBody] CreateMatrixGroupRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await _groups.CreateAsync(new MatrixGroup { Name = request.Name, Description = request.Description }, cancellationToken, request.OperationReason);
        if (result.Status == OperationStatus.Success && _realtime is not null)
            await _realtime.PublishListCompositionAsync(ModelActionExecutionPolicies.MatrixGroupEntityType, result.Value!.Id, cancellationToken);
        return result.Status switch
        {
            OperationStatus.Success => CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value),
            OperationStatus.ValidationError => BadRequest(new { error = result.Error }),
            _ => StatusCode(StatusCodes.Status500InternalServerError)
        };
    }

    [HttpPut("{id}")]
    [ResourcePermission(MatrixGroupPermissions.UpdateAttributes)]
    public async Task<ActionResult<MatrixGroupResponse>> Replace(
        Guid id,
        [FromBody] PutMatrixGroupRequest entity,
        CancellationToken cancellationToken
    )
    {
        var result = await _groups.UpdateAsync(id, entity, cancellationToken);
        if (result.Status == OperationStatus.Success && _realtime is not null)
            await _realtime.PublishRowChangedAsync(ModelActionExecutionPolicies.MatrixGroupEntityType, id, cancellationToken);
        return result.Status switch
        {
            OperationStatus.Success => Ok(result.Value),
            OperationStatus.NotFound => NotFound(),
            OperationStatus.ValidationError => BadRequest(new { error = result.Error }),
            OperationStatus.Conflict => Conflict(new { error = result.Error }),
            _ => StatusCode(StatusCodes.Status500InternalServerError)
        };
    }

    [HttpPost("{id}/update")]
    [ResourcePermission(MatrixGroupPermissions.UpdateAttributes)]
    public Task<ActionResult<MatrixGroupResponse>> ReplaceViaPost(Guid id, [FromBody] PutMatrixGroupRequest request, CancellationToken cancellationToken)
        => Replace(id, request, cancellationToken);

    [HttpPatch("{id}")]
    [ResourcePermission(MatrixGroupPermissions.UpdateAttributes)]
    public async Task<ActionResult<MatrixGroupResponse>> Patch(Guid id, [FromBody] PatchRequest<PutMatrixGroupRequest> request, CancellationToken cancellationToken)
    {
        var current = await _groups.GetDefinitionAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!request.RowVersion.AsSpan().SequenceEqual(current.RowVersion))
            return Conflict(new { error = "El registro cambió. Recargue los datos antes de guardar." });
        PutMatrixGroupRequest incoming;
        try { incoming = PartialUpdateContract<PutMatrixGroupRequest>.Apply(PutMatrixGroupRequest.From(current), request, _jsonOptions); }
        catch (Exception exception) when (exception is JsonException or ValidationException)
        {
            return BadRequest(new { error = "El cambio contiene un valor no admitido por el contrato de actualización." });
        }
        return await Replace(id, incoming, cancellationToken);
    }

    [HttpDelete("{id}")]
    [ResourcePermission(MatrixGroupPermissions.Delete)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _groups.DeleteAsync(id, cancellationToken, reason);
            if ((int)response.Status < 400 && _realtime is not null)
                await _realtime.PublishListCompositionAsync(ModelActionExecutionPolicies.MatrixGroupEntityType, id, cancellationToken);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("{id}/delete")]
    [ResourcePermission(MatrixGroupPermissions.Delete)]
    public Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return Delete(id, cancellationToken);
    }
}
