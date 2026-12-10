using SATAxis.Api.Middleware;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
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

using SATAxis.Api.Security;
using SATAxis.Application.Auth;
namespace SATAxis.Api.Controllers;

[Route("api/personorganizationalassignments")]
[ApiController]
[ResourcePermission(PersonPermissions.Read)]
public sealed class PersonOrganizationalAssignmentsController : DynamicEntityQueryController<PersonOrganizationalAssignment, PersonOrganizationalAssignmentDynamicQueryDto>
{
    private readonly IPersonOrganizationalAssignmentLifecycleService _service;

    public PersonOrganizationalAssignmentsController(
        IPersonOrganizationalAssignmentLifecycleService service,
        ICrudService<PersonOrganizationalAssignment> crud,
        IDynamicEntityQueryService<PersonOrganizationalAssignment> dynamicQueries
    ) : base(crud, dynamicQueries)
    {
        _service = service;
    }

    [HttpPost]
    [ResourcePermission(PersonPermissions.AssignOrganizationalPosition)]
    public async Task<IActionResult> Create(
        [FromBody] CreatePersonOrganizationalAssignmentRequest request,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _service.CreateAsync(request, cancellationToken));
    }

    [HttpPost("approval-preview")]
    [ResourcePermission(PersonPermissions.AssignOrganizationalPosition)]
    [CancellableQuery]
    public async Task<IActionResult> PreviewAssignmentApproval([FromBody] CreatePersonOrganizationalAssignmentRequest request,
        [FromServices] ICurrentSysUserService requester, CancellationToken ct)
    {
        if (requester.SysUserPublicId is not Guid requesterId) return Forbid();
        try { return ToActionResult(await _service.PreviewAssignmentApprovalAsync(request, requesterId, ct)); }
        catch (ResourceVersionConflictException error) { return Conflict(new ApiMessage(error.Message)); }
        catch (InvalidOperationException error) { return BadRequest(new ApiMessage(error.Message)); }
    }

    [HttpPost("{id}/move")]
    [ResourcePermission(PersonPermissions.MoveOrganizationalPosition)]
    public async Task<IActionResult> Move(
        Guid id,
        [FromBody] MovePersonOrganizationalAssignmentRequest request,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _service.MoveAsync(id, request, cancellationToken));
    }

    [HttpPost("{id}/move/approval-preview")]
    [ResourcePermission(PersonPermissions.MoveOrganizationalPosition)]
    [CancellableQuery]
    public async Task<IActionResult> PreviewMovementApproval(Guid id, [FromBody] MovePersonOrganizationalAssignmentRequest request,
        [FromServices] ICurrentSysUserService requester, CancellationToken cancellationToken)
    {
        if (requester.SysUserPublicId is not Guid requesterId) return Forbid();
        try
        {
            return ToActionResult(await _service.PreviewMovementApprovalAsync(id, request, requesterId, cancellationToken));
        }
        catch (ResourceVersionConflictException error) { return Conflict(new ApiMessage(error.Message)); }
        catch (ValidationException error) { return BadRequest(new ApiMessage(error.Message)); }
        catch (InvalidOperationException error) { return BadRequest(new ApiMessage(error.Message)); }
    }

    [HttpPost("{id}/close")]
    [ResourcePermission(PersonPermissions.RemoveOrganizationalAssignment)]
    public async Task<IActionResult> Close(
        Guid id,
        [FromBody] ClosePersonOrganizationalAssignmentRequest request,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _service.CloseAsync(id, request, cancellationToken));
    }

    [HttpPost("{id}/close/approval-preview")]
    [ResourcePermission(PersonPermissions.RemoveOrganizationalAssignment)]
    [CancellableQuery]
    public Task<IActionResult> PreviewClosure(Guid id, [FromBody] ClosePersonOrganizationalAssignmentRequest request,
        [FromServices] ICurrentSysUserService actor, CancellationToken ct) =>
        ReadAssignmentApprovalAsync(actor, requester => _service.PreviewRemovalApprovalAsync(id, request.EffectiveAt, requester, ct));

    [HttpPost("{id}/cancel/approval-preview")]
    [ResourcePermission(PersonPermissions.CancelOrganizationalSchedule)]
    [CancellableQuery]
    public Task<IActionResult> PreviewCancellation(Guid id, [FromServices] ICurrentSysUserService actor, CancellationToken ct) =>
        ReadAssignmentApprovalAsync(actor, requester => _service.PreviewRemovalApprovalAsync(id, null, requester, ct));

    [HttpPost("{id}/makeprimary/approval-preview")]
    [ResourcePermission(PersonPermissions.UpdatePrimaryOrganizationalPosition)]
    [CancellableQuery]
    public Task<IActionResult> PreviewPrimaryChange(Guid id, [FromBody] MakePrimaryPersonOrganizationalAssignmentRequest request,
        [FromServices] ICurrentSysUserService actor, CancellationToken ct) =>
        ReadAssignmentApprovalAsync(actor, requester => _service.PreviewPrimaryApprovalAsync(id, request, requester, ct));

    private async Task<IActionResult> ReadAssignmentApprovalAsync(ICurrentSysUserService actor, Func<Guid, Task<UseCaseResponse>> preview)
    {
        if (actor.SysUserPublicId is not Guid requester) return Forbid();
        try { return ToActionResult(await preview(requester)); }
        catch (ResourceVersionConflictException error) { return Conflict(new ApiMessage(error.Message)); }
        catch (InvalidOperationException error) { return BadRequest(new ApiMessage(error.Message)); }
    }

    [HttpPost("{id}/makeprimary")]
    [ResourcePermission(PersonPermissions.UpdatePrimaryOrganizationalPosition)]
    public async Task<IActionResult> MakePrimary(
        Guid id,
        [FromBody] MakePrimaryPersonOrganizationalAssignmentRequest request,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _service.MakePrimaryAsync(id, request, cancellationToken));
    }

    [HttpPost("{id}/cancel")]
    [ResourcePermission(PersonPermissions.CancelOrganizationalSchedule)]
    public async Task<IActionResult> Cancel(
        Guid id,
        [FromBody] OrganizationalAssignmentReasonRequest request,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _service.CancelFutureAsync(id, request, cancellationToken));
    }

    [HttpGet("movements/{personId}")]
    public async Task<IActionResult> Movements(Guid personId, CancellationToken cancellationToken)
        => Ok(await _service.GetMovementsAsync(personId, cancellationToken));

    [HttpPost("movements/{id}/return/approvalpreview")]
    [ResourcePermission(PersonPermissions.MoveOrganizationalPosition)]
    [CancellableQuery]
    public async Task<IActionResult> PreviewManualReturnApproval(Guid id, [FromBody] CancelOrganizationalPlanRequest request,
        [FromServices] ICurrentSysUserService requester, CancellationToken cancellationToken)
    {
        if (requester.SysUserPublicId is not Guid requesterId) return Forbid();
        try
        {
            return ToActionResult(await _service.PreviewManualReturnApprovalAsync(id, request, requesterId, cancellationToken));
        }
        catch (ResourceVersionConflictException error) { return Conflict(new ApiMessage(error.Message)); }
        catch (ValidationException error) { return BadRequest(new ApiMessage(error.Message)); }
        catch (InvalidOperationException error) { return BadRequest(new ApiMessage(error.Message)); }
    }

    [HttpPost("movements/{id}/cancel")]
    [ResourcePermission(PersonPermissions.CancelOrganizationalSchedule, PersonPermissions.MoveOrganizationalPosition)]
    public async Task<IActionResult> CancelMovement(Guid id, [FromBody] CancelOrganizationalPlanRequest request,
        CancellationToken cancellationToken)
        => ToActionResult(await _service.CancelMovementAsync(id, request, cancellationToken));

    [HttpPost("{id}/cancelclosure")]
    [ResourcePermission(PersonPermissions.CancelOrganizationalSchedule)]
    public async Task<IActionResult> CancelClosure(Guid id, [FromBody] CancelOrganizationalPlanRequest request,
        CancellationToken cancellationToken)
        => ToActionResult(await _service.CancelClosureAsync(id, request, cancellationToken));

    private ObjectResult ToActionResult(
        UseCaseResponse response
    )
    {
        return StatusCode((int)response.Status, response.Value);
    }
}
