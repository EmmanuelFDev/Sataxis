using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Services;
using SATAxis.Api.OpenApi;
using SATAxis.Api.Serialization;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[Route("api/accesspolicyexceptions")]
[ResourcePermission(AccessPolicyExceptionPermissions.Read)]
public sealed class AccessPolicyExceptionsController : DynamicPublicDtoCrudController<AccessPolicyException, AccessPolicyExceptionResponse, SaveAccessPolicyExceptionRequest, AccessPolicyExceptionDynamicQueryDto>
{
    private readonly IAccessCatalogPublicBoundaryService _boundary;
    private readonly IAccessPolicyExceptionLifecycleService _lifecycle;
    private readonly GovernedOperationsRealtimeNotifier? _realtime;

    public AccessPolicyExceptionsController(
        ICrudService<AccessPolicyException> crud,
        IAccessCatalogPublicBoundaryService boundary,
        IAccessPolicyExceptionLifecycleService lifecycle,
        IDynamicEntityQueryService<AccessPolicyException> dynamicQueries,
        GovernedOperationsRealtimeNotifier? realtime = null
    ) : base(crud, dynamicQueries)
    {
        _boundary = boundary;
        _lifecycle = lifecycle;
        _realtime = realtime;
    }

    [HttpGet]
    public override Task<ActionResult<PagedResult<AccessPolicyExceptionResponse>>> List(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null, [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null, CancellationToken cancellationToken = default)
        => string.Equals(sortBy, "visibleStatus", StringComparison.OrdinalIgnoreCase)
            ? ListByVisibleStatusAsync(new(page, pageSize, search, sortBy, sortDir), cancellationToken)
            : base.List(page, pageSize, search, sortBy, sortDir, cancellationToken);

    private async Task<ActionResult<PagedResult<AccessPolicyExceptionResponse>>> ListByVisibleStatusAsync(
        PagedRequest request, CancellationToken cancellationToken)
        => Ok(await _boundary.ListExceptionsByVisibleStatusAsync(request, cancellationToken));

    protected override Task<OperationResult<AccessPolicyException>> ResolveAsync(
        SaveAccessPolicyExceptionRequest request,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ResolveAsync(request, cancellationToken);
    }

    protected override Task<AccessPolicyExceptionResponse> ToResponseAsync(
        AccessPolicyException entity,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponseAsync(entity, cancellationToken);
    }

    protected override Task<IReadOnlyList<AccessPolicyExceptionResponse>> ToResponsesAsync(
        IReadOnlyCollection<AccessPolicyException> entities,
        CancellationToken cancellationToken
    )
    {
        return _boundary.ToResponsesAsync(entities, cancellationToken);
    }

    [HttpPost]
    [ResourcePermission(AccessPolicyExceptionPermissions.Grant)]
    public override async Task<ActionResult<AccessPolicyExceptionResponse>> Create(
        [FromBody] SaveAccessPolicyExceptionRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var resolved = await ResolveAsync(request, cancellationToken);
            if (resolved.Status != OperationStatus.Success)
                return ResolutionError(resolved);
            var result = await _lifecycle.SaveAsync(null, resolved.Value!, cancellationToken, request.OperationReason);
            await PublishIfSuccessfulAsync(result, cancellationToken);
            return ToActionResult(result);
        }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [NonAction]
    public override Task<ActionResult<AccessPolicyExceptionResponse>> Update(
        Guid id,
        [FromBody] SaveAccessPolicyExceptionRequest request,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException("La edición requiere el contrato propio de la excepción y su versión original.");
    }

    [NonAction]
    public override Task<ActionResult<AccessPolicyExceptionResponse>> UpdateViaPost(
        Guid id,
        [FromBody] SaveAccessPolicyExceptionRequest request,
        CancellationToken cancellationToken
    )
    {
        return Update(id, request, cancellationToken);
    }

    [HttpPut("{id}")]
    [HttpPost("{id}/update")]
    [ResourcePermission(AccessPolicyExceptionPermissions.UpdateAttributes, AccessPolicyExceptionPermissions.ExtendValidity)]
    public async Task<IActionResult> Put(Guid id, [FromBody] PutAccessPolicyExceptionRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var response = await _lifecycle.UpdateAsync(id, request, cancellationToken);
            await PublishIfSuccessfulAsync(response, cancellationToken);
            return ToActionResult(response);
        }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPatch("{id}")]
    [PartialUpdateBody(typeof(PutAccessPolicyExceptionRequest))]
    [ResourcePermission(AccessPolicyExceptionPermissions.UpdateAttributes, AccessPolicyExceptionPermissions.ExtendValidity)]
    public async Task<IActionResult> Patch(Guid id, [FromBody] JsonElement payload, CancellationToken cancellationToken)
    {
        try
        {
            var response = await _lifecycle.PatchAsync(id, payload, cancellationToken);
            await PublishIfSuccessfulAsync(response, cancellationToken);
            return ToActionResult(response);
        }
        catch (JsonException) { return BadRequest(new { error = "Los cambios de la excepción no son JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [ResourcePermission(AccessPolicyExceptionPermissions.Revoke)]
    public override async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _lifecycle.RevokeAsync(id, reason, cancellationToken);
            await PublishIfSuccessfulAsync(response, cancellationToken);
            return ToActionResult(response);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [ResourcePermission(AccessPolicyExceptionPermissions.Revoke)]
    public override Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return Delete(id, cancellationToken);
    }

    [HttpPost("{id}/revoke")]
    [ResourcePermission(AccessPolicyExceptionPermissions.Revoke)]
    public async Task<IActionResult> Revoke(
        Guid id,
        [FromBody] RevokeAccessPolicyExceptionRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var response = await _lifecycle.RevokeAsync(id, request.OperationReason, cancellationToken);
            await PublishIfSuccessfulAsync(response, cancellationToken);
            return ToActionResult(response);
        }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    private async Task PublishIfSuccessfulAsync(
        UseCaseResponse response,
        CancellationToken cancellationToken)
    {
        if ((int)response.Status < StatusCodes.Status400BadRequest && _realtime is not null)
        {
            await _realtime.PublishListCompositionAsync(ModelActionExecutionPolicies.AccessPolicyExceptionEntityType, cancellationToken: cancellationToken);
        }
    }

    private ObjectResult ToActionResult(
        UseCaseResponse response
    )
    {
        return StatusCode((int)response.Status, response.Value);
    }
}
