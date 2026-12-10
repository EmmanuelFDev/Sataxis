using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using SATAxis.Api.Services;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[NonController]
[ApiController]
[Route("api/matrixtemplates")]
[ResourcePermission(MatrixTemplatePermissions.Read)]
public sealed class MatrixTemplatesController : DynamicEntityQueryController<MatrixTemplate, MatrixTemplateDynamicQueryDto>
{
    private readonly ICrudService<MatrixTemplate> _crud;
    private readonly IMatrixTemplateApplicationService _templates;
    private readonly IMatrixPublicBoundaryService _boundary;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly GovernedOperationsRealtimeNotifier? _realtime;

    public MatrixTemplatesController(
        ICrudService<MatrixTemplate> crud,
        IMatrixTemplateApplicationService templates,
        IMatrixPublicBoundaryService boundary,
        IDynamicEntityQueryService<MatrixTemplate> dynamicQueries,
        IOptions<JsonOptions>? jsonOptions = null,
        GovernedOperationsRealtimeNotifier? realtime = null
    )
        : base(crud, dynamicQueries)
    {
        _crud = crud;
        _realtime = realtime;
        _templates = templates;
        _boundary = boundary;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<MatrixTemplateResponse>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        var result = await _crud.ListAsync(new PagedRequest(page, pageSize, search, sortBy, sortDir), cancellationToken);
        await _templates.DecorateTemplateDeletionStateAsync(result.Items, cancellationToken);
        var items = await _boundary.ToTemplateResponsesAsync(result.Items, cancellationToken);
        return Ok(new PagedResult<MatrixTemplateResponse>(items, result.Total, result.Page, result.PageSize));
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<MatrixTemplateResponse>> Get(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var entity = await _templates.GetDefinitionAsync(id, cancellationToken);
        return entity is null ? NotFound() : Ok(entity);
    }

    [HttpPost]
    [ResourcePermission(MatrixTemplatePermissions.Create)]
    public async Task<ActionResult<MatrixTemplateResponse>> Create(
        [FromBody] SaveMatrixTemplateRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await _templates.SaveDefinitionAsync(null, request, cancellationToken: cancellationToken);
        if (result.Status != OperationStatus.Success) return this.ToOkOrErrorActionResult(result);
        if (_realtime is not null)
            await _realtime.PublishListCompositionAsync(ModelActionExecutionPolicies.MatrixTemplateEntityType, result.Value!.Id, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = result.Value!.Id }, result.Value);
    }

    [HttpPut("{id}")]
    [ResourcePermission(MatrixTemplatePermissions.UpdateAttributes, MatrixTemplatePermissions.UpdateFields)]
    public async Task<ActionResult<MatrixTemplateResponse>> Update(
        Guid id,
        [FromBody] PutMatrixTemplateRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await _templates.SaveDefinitionAsync(id, request.ToSaveRequest(), request, cancellationToken);
        if (result.Status == OperationStatus.Success && _realtime is not null)
            await _realtime.PublishRowChangedAsync(ModelActionExecutionPolicies.MatrixTemplateEntityType, id, cancellationToken);
        return this.ToOkOrErrorActionResult(result);
    }

    [HttpPatch("{id}")]
    [ResourcePermission(MatrixTemplatePermissions.UpdateAttributes, MatrixTemplatePermissions.UpdateFields)]
    public async Task<ActionResult<MatrixTemplateResponse>> Patch(Guid id, [FromBody] PatchRequest<PutMatrixTemplateRequest> request, CancellationToken cancellationToken)
    {
        var current = await _templates.GetDefinitionAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!request.RowVersion.AsSpan().SequenceEqual(current.RowVersion))
            return Conflict(new { error = "El registro cambió. Recargue los datos antes de guardar." });
        PutMatrixTemplateRequest incoming;
        try
        {
            incoming = PartialUpdateContract<PutMatrixTemplateRequest>.Apply(
                PutMatrixTemplateRequest.From(current), request, _jsonOptions);
        }
        catch (Exception exception) when (exception is JsonException or ValidationException)
        {
            return BadRequest(new { error = "El cambio contiene un valor no admitido por el contrato de actualización." });
        }
        return await Update(id, incoming, cancellationToken);
    }

    [HttpDelete("{id}")]
    [ResourcePermission(MatrixTemplatePermissions.Delete)]
    public async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _templates.DeleteTemplateAsync(id, cancellationToken, reason);
            if ((int)response.Status < 400 && _realtime is not null)
                await _realtime.PublishListCompositionAsync(ModelActionExecutionPolicies.MatrixTemplateEntityType, id, cancellationToken);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpGet("{id}/fields")]
    public async Task<IActionResult> Fields(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var result = await _templates.GetFieldsAsync(id, cancellationToken);
        return result.Status == OperationStatus.Success ? Ok(result.Value) : NotFound();
    }

    [HttpPost("{id}/fields")]
    [ResourcePermission(MatrixTemplatePermissions.UpdateFields)]
    public async Task<IActionResult> AddField(
        Guid id,
        [FromBody] SaveMatrixTemplateFieldRequest field,
        CancellationToken cancellationToken
    )
    {
        if (await _templates.ValidateTemplateMutationAsync(id, cancellationToken) is { } blocked)
        {
            return StatusCode((int)blocked.Status, blocked.Value);
        }
        var result = await _templates.AddFieldAsync(id, field, cancellationToken);
        if (result.Status == OperationStatus.Success && _realtime is not null)
            await _realtime.PublishRowChangedAsync(ModelActionExecutionPolicies.MatrixTemplateEntityType, id, cancellationToken);
        return result.Status switch
        {
            OperationStatus.Success => Ok(result.Value),
            OperationStatus.Conflict => Conflict(new { error = result.Error }),
            OperationStatus.ValidationError => BadRequest(new { error = result.Error }),
            _ => NotFound()
        };
    }
}
