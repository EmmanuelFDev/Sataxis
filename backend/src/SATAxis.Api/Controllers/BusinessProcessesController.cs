using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[Route("api/businessprocesses")]
[ResourcePermission(BusinessProcessPermissions.Read)]
public sealed class BusinessProcessesController : DynamicPublicDtoCrudController<BusinessProcess, BusinessProcessResponse, SaveBusinessProcessRequest, BusinessProcessDynamicQueryDto>
{
    private readonly IFormalOrganizationLifecycleService _lifecycle;
    private readonly IRelationshipPublicBoundaryService _boundary;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly IBusinessProcessModelService _model;
    private readonly IBusinessProcessCatalogService _catalog;

    public BusinessProcessesController(
        ICrudService<BusinessProcess> crud,
        IDynamicEntityQueryService<BusinessProcess> dynamicQueries,
        IFormalOrganizationLifecycleService lifecycle,
        IRelationshipPublicBoundaryService boundary,
        IBusinessProcessCatalogService catalog,
        IBusinessProcessModelService model,
        IOptions<JsonOptions>? jsonOptions = null
    ) : base(crud, dynamicQueries)
    {
        _lifecycle = lifecycle;
        _boundary = boundary;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
        _model = model;
        _catalog = catalog;
    }

    [HttpGet]
    public override async Task<ActionResult<PagedResult<BusinessProcessResponse>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        var filters = Request.Query
            .Where(item => item.Key.StartsWith("filter.", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(
                item => item.Key["filter.".Length..],
                item => item.Value.ToString(),
                StringComparer.OrdinalIgnoreCase
            );
        var result = await _catalog.ListAsync(
            new PagedRequest(page, pageSize, search, sortBy, sortDir, filters),
            cancellationToken
        );
        var items = await ToResponsesAsync(result.Items, cancellationToken);
        return Ok(new PagedResult<BusinessProcessResponse>(items, result.Total, result.Page, result.PageSize));
    }

    [HttpPost]
    [ResourcePermission(BusinessProcessPermissions.Create)]
    public override async Task<ActionResult<BusinessProcessResponse>> Create([FromBody] SaveBusinessProcessRequest request, CancellationToken cancellationToken)
    {
        var response = await _model.CreateAsync(request, cancellationToken);
        return StatusCode((int)response.Status, response.Value);
    }

    [NonAction]
    public override Task<ActionResult<BusinessProcessResponse>> Update(Guid id, SaveBusinessProcessRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición requiere el contrato PUT específico del catálogo.");

    [NonAction]
    public override Task<ActionResult<BusinessProcessResponse>> UpdateViaPost(Guid id, SaveBusinessProcessRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición requiere el contrato PUT específico del catálogo.");

    [HttpPut("{id}")]
    [ResourcePermission(BusinessProcessPermissions.UpdateAttributes, BusinessProcessPermissions.Activate,
        BusinessProcessPermissions.Deactivate, BusinessProcessPermissions.Create)]
    public async Task<ActionResult<BusinessProcessResponse>> Replace(Guid id, [FromBody] PutBusinessProcessRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var response = await _model.SaveAsync(id, request, cancellationToken);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (ResourceVersionConflictException exception)
        {
            return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, exception));
        }
    }

    [HttpPost("{id}/update")]
    [ResourcePermission(BusinessProcessPermissions.UpdateAttributes, BusinessProcessPermissions.Activate,
        BusinessProcessPermissions.Deactivate, BusinessProcessPermissions.Create)]
    public Task<ActionResult<BusinessProcessResponse>> ReplaceViaPost(Guid id, [FromBody] PutBusinessProcessRequest request, CancellationToken cancellationToken)
        => Replace(id, request, cancellationToken);

    [HttpPatch("{id}")]
    [ResourcePermission(BusinessProcessPermissions.UpdateAttributes, BusinessProcessPermissions.Activate,
        BusinessProcessPermissions.Deactivate, BusinessProcessPermissions.Create)]
    public async Task<ActionResult<BusinessProcessResponse>> Patch(Guid id, [FromBody] PatchRequest<PutBusinessProcessRequest> request, CancellationToken cancellationToken)
    {
        var current = await Crud.GetByPublicIdAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!current.RowVersion.SequenceEqual(request.RowVersion))
            return Conflict(new { error = "El Proceso de Negocio cambió desde su lectura. Recargue los datos antes de guardar." });
        try
        {
            var original = PutBusinessProcessRequest.From(await _boundary.ToResponseAsync(current, cancellationToken));
            return await Replace(id, PartialUpdateContract<PutBusinessProcessRequest>.Apply(original, request, _jsonOptions), cancellationToken);
        }
        catch (JsonException)
        {
            return BadRequest(new { error = "Los valores no coinciden con el contrato del Proceso de Negocio." });
        }
        catch (ValidationException exception)
        {
            return BadRequest(new { error = exception.Message });
        }
    }

    protected override Task<OperationResult<BusinessProcess>> ResolveAsync(
        SaveBusinessProcessRequest request,
        CancellationToken cancellationToken
    ) => _boundary.ResolveAsync(request, cancellationToken);

    protected override Task<BusinessProcessResponse> ToResponseAsync(
        BusinessProcess entity,
        CancellationToken cancellationToken
    ) => _boundary.ToResponseAsync(entity, cancellationToken);

    protected override Task<IReadOnlyList<BusinessProcessResponse>> ToResponsesAsync(
        IReadOnlyCollection<BusinessProcess> entities,
        CancellationToken cancellationToken
    ) => _boundary.ToResponsesAsync(entities, cancellationToken);

    [HttpDelete("{id}")]
    [ResourcePermission(BusinessProcessPermissions.Delete)]
    public override async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _lifecycle.DeleteBusinessProcessAsync(id, cancellationToken, reason);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [ResourcePermission(BusinessProcessPermissions.Delete)]
    public override Task<IActionResult> DeleteViaPost(Guid id, CancellationToken cancellationToken) =>
        Delete(id, cancellationToken);
}
