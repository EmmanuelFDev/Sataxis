using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using SATAxis.Api.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Serialization;
using SATAxis.Api.Services;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[Route("api/accessremediationtasks")]
[ApiController]
[Authorize]
[SATAxis.Api.Security.AccessTaskReadPermission]
public sealed class AccessRemediationTasksController
    : DynamicEntityQueryController<AccessRemediationTask, AccessRemediationTaskDynamicQueryDto>
{
    private IManualBusinessActionService ManualActions => _manualActions ?? throw new InvalidOperationException("No está disponible el gobierno de operaciones manuales.");
    private readonly IManualBusinessActionService? _manualActions;
    private readonly IAccessRemediationTaskService _service;
    private readonly GovernedOperationsRealtimeNotifier? _realtime;

    public AccessRemediationTasksController(
        ICrudService<AccessRemediationTask> crud,
        IDynamicEntityQueryService<AccessRemediationTask> dynamicQueries,
        IAccessRemediationTaskService service,
        GovernedOperationsRealtimeNotifier? realtime = null,
        IManualBusinessActionService? manualActions = null
    )
        : base(crud, dynamicQueries)
    {
        _manualActions = manualActions;
        _service = service;
        _realtime = realtime;
    }

    private async Task PublishRealtimeAsync(CancellationToken ct, Guid? taskId = null)
    {
        if (_realtime is not null)
        {
            if (taskId.HasValue)
            {
                await _realtime.PublishAsync([
                    GovernedOperationRealtimeChangeDto.RowChanged("AccessRemediationTask", taskId.Value),
                    GovernedOperationRealtimeChangeDto.ListComposition("AccessRemediationTask")
                ], ct);
            }
            else
            {
                await _realtime.PublishListCompositionAsync("AccessRemediationTask", cancellationToken: ct);
            }
        }
    }

    [HttpGet("bydeviation/{deviationId}")]
    [ResourcePermission(AccessDeviationPermissions.Read)]
    public async Task<IActionResult> ByDeviation(Guid deviationId, [FromServices] IResourcePermissionEvaluator permissions, CancellationToken ct)
    {
        if (deviationId == Guid.Empty) return BadRequest(new { message = "El identificador público del hallazgo no es válido." });
        var result = await _service.GetDeviationContextAsync(deviationId, ct);
        if (result is null) return NotFound();
        var grants = await permissions.ReadCurrentAsync(ct);
        return Ok(grants.Contains(ChangeTaskPermissions.Read, StringComparer.Ordinal)
            ? result : new AccessDeviationRemediationContext(null, result.CanStartNewDecision));
    }

    [HttpPost("create/reason-preview")]
    [ResourcePermission(AccessDeviationPermissions.Grant, AccessDeviationPermissions.Revoke, AccessOperationPermissions.Review)]
    [CancellableQuery]
    public async Task<ActionResult<OperationReasonPrompt>> PreviewCreationReason(
        [FromBody] CreateAccessRemediationRequest request, [FromServices] ICurrentSysUserService currentUser, CancellationToken ct)
    {
        try { return Ok(await ManualActions.PreviewRemediationReasonAsync(request, ct, currentUser.SysUserPublicId)); }
        catch (Exception error) when (error is ValidationException or InvalidOperationException)
        { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("create")]
    [ResourcePermission(AccessDeviationPermissions.Grant, AccessDeviationPermissions.Revoke, AccessOperationPermissions.Review)]
    public async Task<IActionResult> CreateTask(
        [FromBody] CreateAccessRemediationRequest request,
        CancellationToken ct
    )
    {
        try
        {
            var result = await ManualActions.RequestRemediationAsync(request, ct);
            await PublishRealtimeAsync(ct);
            return Ok(result);
        }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("{id}/assign/{responsibleSysUserId}")]
    [ResourcePermission(AccessOperationPermissions.Execute)]
    public async Task<IActionResult> Assign(
        Guid id,
        Guid responsibleSysUserId,
        CancellationToken ct
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, ct);
            var result = await _service.AssignAsync(id, responsibleSysUserId, reason, ct);
            if (result is null) return NotFound();
            await PublishRealtimeAsync(ct, id);
            return Ok(new { id = result.PublicId });
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("{id}/approve")]
    [SATAxis.Api.Security.AssignedApproval("Access", "id")]
    [Authorize]
    public async Task<IActionResult> Approve(
        Guid id,
        [FromBody] AccessRemediationApprovalDecisionRequest request,
        CancellationToken ct
    )
    {
        var result = await _service.ApproveAsync(id, request.Comment ?? string.Empty, ct, request.WorkflowId, request.ExpectedLevel, request.ObligationId, request.CycleId, request.RowVersion);
        if (result is null) return NotFound();
        await PublishRealtimeAsync(ct, id);
        return Ok(new { id = result.PublicId });
    }

    [HttpPost("{id}/reject")]
    [SATAxis.Api.Security.AssignedApproval("Access", "id")]
    [Authorize]
    public async Task<IActionResult> Reject(
        Guid id,
        [FromBody] AccessRemediationApprovalDecisionRequest request,
        CancellationToken ct
    )
    {
        var result = await _service.RejectAsync(id, request.Comment ?? string.Empty, ct, request.WorkflowId, request.ExpectedLevel, request.ObligationId, request.CycleId, request.RowVersion);
        if (result is null) return NotFound();
        await PublishRealtimeAsync(ct, id);
        return Ok(new { id = result.PublicId });
    }

    [HttpPost("{id}/reopen")]
    [ResourcePermission(AccessOperationPermissions.Verify)]
    public async Task<IActionResult> Reopen(
        Guid id,
        [FromBody] SimpleCommentRequest request,
        CancellationToken ct
    )
    {
        var result = await _service.ReopenAsync(id, request.Comment ?? string.Empty, ct);
        if (result is null) return NotFound();
        await PublishRealtimeAsync(ct, id);
        return Ok(new { id = result.PublicId });
    }

    [HttpPost("{id}/recalculate")]
    [ResourcePermission(AccessOperationPermissions.Execute)]
    public async Task<IActionResult> Recalculate(Guid id, [FromBody] SimpleCommentRequest request, CancellationToken ct)
    {
        var result = await _service.RecalculateAsync(id, request.Comment ?? string.Empty, ct);
        if (result is null) return NotFound();
        await PublishRealtimeAsync(ct, id);
        return Ok(await _service.GetOperationalAsync(id, ct));
    }

    [HttpGet("{id}/events")]
    public async Task<ActionResult<PagedResult<AccessRemediationEventDto>>> Events(
        Guid id,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default
    )
    {
        return Ok(await _service.ListEventsAsync(id, page, pageSize, ct));
    }

    [HttpGet("operational")]
    public async Task<IActionResult> Operational(
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        [FromQuery] Guid? runId = null,
        [FromQuery] Guid? certificationCampaignId = null,
        [FromQuery] int take = 1000,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null,
        CancellationToken ct = default
    )
    {
        return Ok(await _service.ListOperationalAsync(new AccessRemediationOperationalFilter(from, to, runId, certificationCampaignId, take, search, status), ct));
    }

    [HttpGet("operationalpaged")]
    public async Task<IActionResult> OperationalPaged(
        [FromQuery] string? search = null, [FromQuery] string? status = null,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50,
        [FromQuery] DateTimeOffset? from = null, [FromQuery] DateTimeOffset? to = null,
        [FromQuery] Guid? runId = null, [FromQuery] Guid? certificationCampaignId = null,
        CancellationToken ct = default,
        [FromQuery] string? sortBy = null, [FromQuery] string? sortDir = null,
        [FromQuery] string? remediationType = null,
        [FromQuery] Guid? personId = null,
        [FromQuery] Guid? accessDeviationId = null)
    {
        return Ok(await _service.ListOperationalPageAsync(
            new AccessRemediationOperationalFilter(
                from,
                to,
                runId,
                certificationCampaignId,
                Search: search,
                Status: status,
                SortBy: sortBy,
                SortDir: sortDir,
                RemediationType: remediationType,
                PersonId: personId,
                AccessDeviationId: accessDeviationId
            ), page, pageSize, ct));
    }

    [HttpGet("{id}/operational")]
    public async Task<IActionResult> OperationalItem(Guid id, CancellationToken ct)
    {
        var item = await _service.GetOperationalAsync(id, ct);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpPost("{id}/completemanual")]
    [ResourcePermission(AccessOperationPermissions.Verify)]
    public async Task<IActionResult> Complete(
        Guid id,
        [FromBody] AccessRemediationManualCompletionRequest request,
        CancellationToken ct
    )
    {
        var result = await _service.CompleteManualAsync(id, request, ct);
        if (result is null) return NotFound();
        await PublishRealtimeAsync(ct, id);
        return Ok(new { id = result.PublicId });
    }

    [HttpPost("{id}/exception")]
    [ResourcePermission(AccessOperationPermissions.RequestException)]
    public async Task<IActionResult> Exception(
        Guid id,
        [FromBody] AccessRemediationExceptionRequest request,
        CancellationToken ct
    )
    {
        var result = await _service.RegisterExceptionAsync(id, request, ct);
        if (result is null) return NotFound();
        await PublishRealtimeAsync(ct, id);
        return Ok(new { id = result.PublicId });
    }

    [HttpPost("{id}/verify")]
    [ResourcePermission(AccessOperationPermissions.Verify)]
    public async Task<IActionResult> Verify(
        Guid id,
        [FromBody] AccessRemediationVerificationRequest request,
        CancellationToken ct
    )
    {
        var result = await _service.VerifyAsync(id, request, ct);
        if (result is null) return NotFound();
        await PublishRealtimeAsync(ct, id);
        return Ok(new { id = result.PublicId });
    }

    [HttpPost("{id}/observe")]
    [ResourcePermission(AccessOperationPermissions.Execute)]
    public async Task<ActionResult<ExecutionQueueItemDto>> Observe(
        Guid id, [FromBody] ObserveAccessRemediationRequest request,
        [FromServices] IAccessRemediationObservationService observation, CancellationToken cancellationToken)
    {
        var result = await observation.QueueAsync(id, request.Comment, cancellationToken);
        if (result is null) return NotFound();
        await PublishRealtimeAsync(cancellationToken, id);
        return Ok(result);
    }

    [HttpPost("{id}/manualfailurerecovery")]
    [ResourcePermission(AccessOperationPermissions.Execute)]
    public async Task<ActionResult<ExecutionQueueItemDto>> ResolveManualFailure(
        Guid id, [FromBody] ManualFailureRecoveryRequest request,
        [FromServices] IAccessRemediationObservationService observation, CancellationToken cancellationToken)
    {
        var result = await observation.QueueManualFailureRecoveryAsync(id, request, cancellationToken);
        if (result is null) return NotFound();
        await PublishRealtimeAsync(cancellationToken, id);
        return Ok(result);
    }

    [HttpPost("{id}/saprecovery")]
    [ResourcePermission(AccessOperationPermissions.Execute)]
    public async Task<ActionResult<ExecutionQueueItemDto>> RecoverSapResult(
        Guid id, [FromBody] SapRoleRecoveryRequest request,
        [FromServices] IAccessRemediationObservationService observation, CancellationToken cancellationToken)
    {
        var result = await observation.QueueSapRecoveryAsync(id, request, cancellationToken);
        if (result is null) return NotFound();
        await PublishRealtimeAsync(cancellationToken, id);
        return Ok(result);
    }

    [HttpPost("{id}/queue")]
    [ResourcePermission(AccessOperationPermissions.Dispatch, AccessOperationPermissions.RetryDispatch)]
    public async Task<IActionResult> Queue(
        Guid id,
        [FromBody] QueueAccessRemediationRequest request,
        CancellationToken ct
    )
    {
        try
        {
            var result = await _service.QueueAsync(id, request, ct);
            if (result is null) return NotFound();
            await PublishRealtimeAsync(ct, id);
            return Ok(result);
        }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("{id}/operationreason")]
    [ResourcePermission(AccessOperationPermissions.Execute)]
    public async Task<IActionResult> SupplyOperationReason(Guid id, [FromBody] SupplyOperationReasonRequest request, CancellationToken ct)
    {
        try
        {
            Validator.ValidateObject(request, new ValidationContext(request), true);
            var task = await _service.SupplyOperationReasonAsync(id, request, ct);
            if (task is null) return NotFound();
            await PublishRealtimeAsync(ct, id);
            return Ok(await _service.GetOperationalAsync(id, ct));
        }
        catch (ResourceVersionConflictException error) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, error)); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("apply")]
    [ResourcePermission(AccessOperationPermissions.Dispatch, AccessOperationPermissions.RetryDispatch)]
    public async Task<ActionResult<AccessRemediationBulkQueueResultDto>> Apply(
        [FromBody] ApplyAccessRemediationTasksRequest request,
        CancellationToken ct
    )
    {
        try
        {
            var result = await _service.ApplyAsync(request, ct);
            await PublishRealtimeAsync(ct);
            return Ok(result);
        }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }
}
