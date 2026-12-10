using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Batch;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[Route("api/technicalaccessresources")]
[ResourcePermission(TechnicalRolePermissions.Read)]
[ResourcePermission(TechnicalPermissionPermissions.Read)]
public sealed class TechnicalAccessResourcesController : DynamicPublicDtoCrudController<TechnicalAccessResource, TechnicalAccessResourceResponse, SaveTechnicalAccessResourceRequest, TechnicalAccessResourceCatalogQueryDto>
{
    private readonly IRelationshipPublicBoundaryService _boundary;

    public TechnicalAccessResourcesController(
        ICrudService<TechnicalAccessResource> crud,
        IDynamicEntityQueryService<TechnicalAccessResource> dynamicQueries,
        IRelationshipPublicBoundaryService boundary
    ) : base(crud, dynamicQueries)
    {
        _boundary = boundary;
    }

    [NonAction]
    public override async Task<ActionResult<TechnicalAccessResourceResponse>> Create(
        [FromBody] SaveTechnicalAccessResourceRequest request,
        CancellationToken cancellationToken
    )
    {
        var resolved = await ResolveAsync(request, cancellationToken);
        if (resolved.Status != OperationStatus.Success)
        {
            return ResolutionError(resolved);
        }
        var entity = resolved.Value!;
        entity.ResourceType = TechnicalAccessResourceTypes.Normalize(entity.ResourceType);
        ClearResolvedIdentity(entity);
        var created = await Crud.CreateAsync(entity, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = created.PublicId }, await ToResponseAsync(created, cancellationToken));
    }

    [NonAction]
    public override Task<ActionResult<TechnicalAccessResourceResponse>> Update(
        Guid id,
        [FromBody] SaveTechnicalAccessResourceRequest entity,
        CancellationToken cancellationToken
    )
    {
        return UpdatePreservingResolvedIdentityAsync(id, entity, cancellationToken);
    }

    [NonAction]
    public override Task<ActionResult<TechnicalAccessResourceResponse>> UpdateViaPost(
        Guid id,
        [FromBody] SaveTechnicalAccessResourceRequest entity,
        CancellationToken cancellationToken
    )
    {
        return UpdatePreservingResolvedIdentityAsync(id, entity, cancellationToken);
    }

    private async Task<ActionResult<TechnicalAccessResourceResponse>> UpdatePreservingResolvedIdentityAsync(
        Guid id,
        SaveTechnicalAccessResourceRequest request,
        CancellationToken cancellationToken
    )
    {
        var current = await Crud.GetByPublicIdAsync(id, cancellationToken);
        if (current is null)
        {
            return NotFound();
        }
        var resolved = await _boundary.ResolveTechnicalAccessResourceAsync(request, id, cancellationToken);
        if (resolved.Status != OperationStatus.Success)
        {
            return ResolutionError(resolved);
        }
        var entity = resolved.Value!;
        entity.ResourceType = TechnicalAccessResourceTypes.Normalize(entity.ResourceType);
        entity.ResolvedExternalReference = current.ResolvedExternalReference;
        entity.ResolvedExternalReferenceType = current.ResolvedExternalReferenceType;
        entity.ResolvedResourcePath = current.ResolvedResourcePath;
        var updated = await Crud.UpdateByInternalIdAsync(current.Id, entity, cancellationToken);
        return updated is null ? NotFound() : Ok(await ToResponseAsync(updated, cancellationToken));
    }

    [NonAction]
    public override Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return AdministrativeMutationNotAvailableAsync();
    }

    [NonAction]
    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return AdministrativeMutationNotAvailableAsync();
    }

    private Task<IActionResult> AdministrativeMutationNotAvailableAsync()
    {
        return Task.FromResult<IActionResult>(StatusCode(StatusCodes.Status405MethodNotAllowed, new
               {
                   message = "La administración independiente de Recursos de Acceso Técnico no está disponible."
               }));
    }

    private static void ClearResolvedIdentity(
        TechnicalAccessResource entity
    )
    {
        entity.ResolvedExternalReference = string.Empty;
        entity.ResolvedExternalReferenceType = string.Empty;
        entity.ResolvedResourcePath = null;
    }

    protected override Task<OperationResult<TechnicalAccessResource>> ResolveAsync(
        SaveTechnicalAccessResourceRequest request,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ResolveAsync(request, cancellationToken);
    }

    protected override Task<TechnicalAccessResourceResponse> ToResponseAsync(
        TechnicalAccessResource entity,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponseAsync(entity, cancellationToken);
    }

    protected override Task<IReadOnlyList<TechnicalAccessResourceResponse>> ToResponsesAsync(
        IReadOnlyCollection<TechnicalAccessResource> entities,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponsesAsync(entities, cancellationToken);
    }
}
