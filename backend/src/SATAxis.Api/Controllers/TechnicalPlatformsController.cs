using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.Extensions.Options;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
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

[Route("api/technicalplatforms")]
[ResourcePermission(TechnicalPlatformPermissions.Read)]
public sealed class TechnicalPlatformsController : DynamicPublicDtoCrudController<TechnicalPlatform, TechnicalPlatformResponse, SaveTechnicalPlatformRequest, TechnicalPlatformDynamicQueryDto>
{
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly ITechnicalPlatformModelService _model;
    private readonly IAccessCatalogPublicBoundaryService _publicBoundary;
    private readonly ITechnicalCatalogLifecycleService _lifecycle;

    public TechnicalPlatformsController(
        ICrudService<TechnicalPlatform> crud,
        IDynamicEntityQueryService<TechnicalPlatform> dynamicQueries,
        IAccessCatalogPublicBoundaryService publicBoundary,
        ITechnicalCatalogLifecycleService lifecycle,
        ITechnicalPlatformModelService model,
        IOptions<JsonOptions>? jsonOptions = null
    ) : base(crud, dynamicQueries)
    {
        _publicBoundary = publicBoundary;
        _lifecycle = lifecycle;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new(JsonSerializerDefaults.Web);
        _model = model;
    }

    protected override Task<OperationResult<TechnicalPlatform>> ResolveAsync(
        SaveTechnicalPlatformRequest request,
        CancellationToken cancellationToken
    )
    {
        return _publicBoundary.ResolveAsync(request, cancellationToken);
    }

    protected override Task<TechnicalPlatformResponse> ToResponseAsync(
        TechnicalPlatform entity,
        CancellationToken cancellationToken
    )
    {
        return _publicBoundary.ToResponseAsync(entity, cancellationToken);
    }

    protected override Task<IReadOnlyList<TechnicalPlatformResponse>> ToResponsesAsync(
        IReadOnlyCollection<TechnicalPlatform> entities,
        CancellationToken cancellationToken
    )
    {
        return _publicBoundary.ToResponsesAsync(entities, cancellationToken);
    }

    [HttpPost]
    [ResourcePermission(TechnicalPlatformPermissions.Create, TechnicalPlatformPermissions.UpdateAttributes, TechnicalPlatformPermissions.Activate, TechnicalPlatformPermissions.Deactivate)]
    public override async Task<ActionResult<TechnicalPlatformResponse>> Create([FromBody] SaveTechnicalPlatformRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var response = await _model.CreateAsync(request, cancellationToken);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [NonAction]
    public override Task<ActionResult<TechnicalPlatformResponse>> Update(Guid id, SaveTechnicalPlatformRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición requiere el contrato PUT específico del catálogo.");

    [NonAction]
    public override Task<ActionResult<TechnicalPlatformResponse>> UpdateViaPost(Guid id, SaveTechnicalPlatformRequest request, CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición requiere el contrato PUT específico del catálogo.");

    [HttpPut("{id}")]
    [ResourcePermission(TechnicalPlatformPermissions.Create, TechnicalPlatformPermissions.UpdateAttributes, TechnicalPlatformPermissions.Activate, TechnicalPlatformPermissions.Deactivate)]
    public async Task<ActionResult<TechnicalPlatformResponse>> Replace(Guid id, [FromBody] PutTechnicalPlatformRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var response = await _model.SaveAsync(id, request, cancellationToken);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (ResourceVersionConflictException error) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, error)); }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("{id}/update")]
    [ResourcePermission(TechnicalPlatformPermissions.Create, TechnicalPlatformPermissions.UpdateAttributes, TechnicalPlatformPermissions.Activate, TechnicalPlatformPermissions.Deactivate)]
    public Task<ActionResult<TechnicalPlatformResponse>> ReplaceViaPost(Guid id, [FromBody] PutTechnicalPlatformRequest request, CancellationToken cancellationToken)
        => Replace(id, request, cancellationToken);

    [HttpPatch("{id}")]
    [ResourcePermission(TechnicalPlatformPermissions.Create, TechnicalPlatformPermissions.UpdateAttributes, TechnicalPlatformPermissions.Activate, TechnicalPlatformPermissions.Deactivate)]
    public async Task<ActionResult<TechnicalPlatformResponse>> Patch(Guid id, [FromBody] PatchRequest<PutTechnicalPlatformRequest> request, CancellationToken cancellationToken)
    {
        var current = await Crud.GetByPublicIdAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!current.RowVersion.SequenceEqual(request.RowVersion))
            return Conflict(new { error = "La Plataforma Técnica cambió desde su lectura. Recargue los datos antes de guardar." });
        try
        {
            var original = PutTechnicalPlatformRequest.From(await _publicBoundary.ToResponseAsync(current, cancellationToken));
            return await Replace(id, PartialUpdateContract<PutTechnicalPlatformRequest>.Apply(original, request, _jsonOptions), cancellationToken);
        }
        catch (JsonException) { return BadRequest(new { error = "Los valores no coinciden con el contrato de Plataforma Técnica." }); }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpDelete("{id}")]
    [ResourcePermission(TechnicalPlatformPermissions.Create, TechnicalPlatformPermissions.UpdateAttributes, TechnicalPlatformPermissions.Activate, TechnicalPlatformPermissions.Deactivate)]
    public override async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _lifecycle.DeleteTechnicalPlatformAsync(id, cancellationToken, reason);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [ResourcePermission(TechnicalPlatformPermissions.Delete)]
    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return Delete(id, cancellationToken);
    }
}
