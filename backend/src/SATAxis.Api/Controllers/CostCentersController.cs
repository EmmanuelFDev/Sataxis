using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[Route("api/costcenters")]
[ResourcePermission(CostCenterPermissions.Read)]
public sealed class CostCentersController : DynamicPublicDtoCrudController<CostCenter, CostCenterResponse, SaveCostCenterRequest, CostCenterDynamicQueryDto>
{
    private readonly IFormalOrganizationLifecycleService _lifecycle;
    private readonly IRelationshipPublicBoundaryService _boundary;
    private readonly ICostCenterApplicationService _costCenterService;
    private readonly JsonSerializerOptions _jsonOptions;

    public CostCentersController(
        ICrudService<CostCenter> crud,
        IDynamicEntityQueryService<CostCenter> dynamicQueries,
        IFormalOrganizationLifecycleService lifecycle,
        IRelationshipPublicBoundaryService boundary,
        ICostCenterApplicationService costCenterService,
        IOptions<JsonOptions>? jsonOptions = null
    ) : base(crud, dynamicQueries)
    {
        _lifecycle = lifecycle;
        _boundary = boundary;
        _costCenterService = costCenterService;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions
            ?? new JsonSerializerOptions(JsonSerializerDefaults.Web);
    }

    [HttpGet]
    public override async Task<ActionResult<PagedResult<CostCenterResponse>>> List(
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
                StringComparer.OrdinalIgnoreCase);
        var result = await Crud.ListAsync(
            new PagedRequest(page, pageSize, search, sortBy, sortDir, filters),
            cancellationToken);
        var items = await _boundary.ToResponsesAsync(result.Items, cancellationToken);
        return Ok(new PagedResult<CostCenterResponse>(items, result.Total, result.Page, result.PageSize));
    }

    [HttpGet("{id}")]
    public override async Task<ActionResult<CostCenterResponse>> Get(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var response = await _costCenterService.GetAsync(id, cancellationToken);
        return StatusCode((int)response.Status, response.Value);
    }

    [HttpPost]
    [ResourcePermission(CostCenterPermissions.Create)]
    public override async Task<ActionResult<CostCenterResponse>> Create(
        [FromBody] SaveCostCenterRequest request,
        CancellationToken cancellationToken
    )
    {
        var response = await _costCenterService.CreateAsync(request, cancellationToken);
        if (response.Status == UseCaseHttpStatus.Created && response.Value is CostCenterResponse created)
        {
            return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
        }
        return StatusCode((int)response.Status, response.Value);
    }

    [NonAction]
    public override Task<ActionResult<CostCenterResponse>> Update(
        Guid id,
        SaveCostCenterRequest request,
        CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición requiere el contrato PUT específico del catálogo.");

    [NonAction]
    public override Task<ActionResult<CostCenterResponse>> UpdateViaPost(
        Guid id,
        SaveCostCenterRequest request,
        CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición requiere el contrato PUT específico del catálogo.");

    [HttpPut("{id}")]
    [ResourcePermission(CostCenterPermissions.UpdateAttributes, CostCenterPermissions.Activate,
        CostCenterPermissions.Deactivate, CostCenterPermissions.Create)]
    public async Task<ActionResult<CostCenterResponse>> Replace(
        Guid id,
        [FromBody] PutCostCenterRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            Validator.ValidateObject(request, new ValidationContext(request), validateAllProperties: true);
        }
        catch (ValidationException error)
        {
            return BadRequest(new { error = error.Message });
        }

        var currentResponse = await _costCenterService.GetAsync(id, cancellationToken);
        if (currentResponse.Status != UseCaseHttpStatus.Ok || currentResponse.Value is not CostCenterResponse current)
        {
            return StatusCode((int)currentResponse.Status, currentResponse.Value);
        }
        if (!current.RowVersion.AsSpan().SequenceEqual(request.RowVersion))
        {
            return Conflict(new { error = "El recurso cambió desde su lectura. Recargue los datos antes de guardar." });
        }

        var before = PutCostCenterRequest.From(current);
        var intent = PartialUpdateContract<PutCostCenterRequest>.Describe(
            before,
            request,
            _jsonOptions,
            request.RequestedProperties);
        try
        {
            var response = await _costCenterService.UpdateAsync(id, request, intent, cancellationToken);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (ResourceVersionConflictException error)
        {
            return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, error));
        }
    }

    [HttpPost("{id}/update")]
    [ResourcePermission(CostCenterPermissions.UpdateAttributes, CostCenterPermissions.Activate,
        CostCenterPermissions.Deactivate, CostCenterPermissions.Create)]
    public Task<ActionResult<CostCenterResponse>> ReplaceViaPost(
        Guid id,
        [FromBody] PutCostCenterRequest request,
        CancellationToken cancellationToken)
        => Replace(id, request, cancellationToken);

    [HttpPatch("{id}")]
    [ResourcePermission(CostCenterPermissions.UpdateAttributes, CostCenterPermissions.Activate,
        CostCenterPermissions.Deactivate, CostCenterPermissions.Create)]
    public async Task<ActionResult<CostCenterResponse>> Patch(
        Guid id,
        [FromBody] PatchRequest<PutCostCenterRequest> request,
        CancellationToken cancellationToken)
    {
        var currentResponse = await _costCenterService.GetAsync(id, cancellationToken);
        if (currentResponse.Status != UseCaseHttpStatus.Ok || currentResponse.Value is not CostCenterResponse current)
        {
            return StatusCode((int)currentResponse.Status, currentResponse.Value);
        }
        if (!current.RowVersion.AsSpan().SequenceEqual(request.RowVersion))
        {
            return Conflict(new { error = "El recurso cambió desde su lectura. Recargue los datos antes de guardar." });
        }

        PutCostCenterRequest replacement;
        try
        {
            replacement = PartialUpdateContract<PutCostCenterRequest>.Apply(
                PutCostCenterRequest.From(current),
                request,
                _jsonOptions);
        }
        catch (JsonException)
        {
            return BadRequest(new { error = "Los valores del cambio no coinciden con el contrato del catálogo." });
        }
        catch (ValidationException error)
        {
            return BadRequest(new { error = error.Message });
        }

        return await Replace(id, replacement, cancellationToken);
    }

    [HttpDelete("{id}")]
    [ResourcePermission(CostCenterPermissions.Delete)]
    public override async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _lifecycle.DeleteCostCenterAsync(id, cancellationToken, reason);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [ResourcePermission(CostCenterPermissions.Delete)]
    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return Delete(id, cancellationToken);
    }

    protected override Task<OperationResult<CostCenter>> ResolveAsync(
        SaveCostCenterRequest request,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ResolveAsync(request, cancellationToken);
    }

    protected override Task<CostCenterResponse> ToResponseAsync(
        CostCenter entity,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponseAsync(entity, cancellationToken);
    }

    protected override Task<IReadOnlyList<CostCenterResponse>> ToResponsesAsync(
        IReadOnlyCollection<CostCenter> entities,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponsesAsync(entities, cancellationToken);
    }
}
