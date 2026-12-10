using Microsoft.AspNetCore.Authorization;
using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Services;
using SATAxis.Api.OpenApi;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accesschangetasks")]
[Authorize]
[SATAxis.Api.Security.AccessTaskReadPermission]
public sealed class AccessChangeTasksController : ControllerBase
{
    private readonly IAccessChangeTaskApplicationService _tasks;
    private readonly IAgileExpirationService _agileExpiration;
    private readonly GovernedOperationsRealtimeNotifier? _realtime;
    private readonly IGovernancePolicyModelService? _policyModel;
    private IGovernancePolicyModelService PolicyModel => _policyModel
        ?? throw new InvalidOperationException("No está disponible el gobierno de políticas.");

    public AccessChangeTasksController(
        IAccessChangeTaskApplicationService tasks,
        IAgileExpirationService agileExpiration,
        GovernedOperationsRealtimeNotifier? realtime = null,
        IGovernancePolicyModelService? policyModel = null
    )
    {
        _tasks = tasks;
        _agileExpiration = agileExpiration;
        _realtime = realtime;
        _policyModel = policyModel;
    }

    [HttpGet]
    public async Task<ActionResult<AccessChangeOperationalPage>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 100,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null,
        [FromQuery] string? entityType = null,
        CancellationToken cancellationToken = default,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null
    )
    {
        return Ok(await _tasks.ListAsync(page, pageSize, search, status, entityType, cancellationToken, sortBy, sortDir));
    }

    [HttpGet("{id}")]
    [SATAxis.Api.Security.AssignedApproval("Model", "id")]
    public async Task<ActionResult<AccessChangeTaskDto>> GetById(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var task = await _tasks.GetByIdAsync(id, cancellationToken);
        return task is null ? NotFound() : Ok(task);
    }

    [HttpGet("approval-capability")]
    [SATAxis.Api.Security.ApprovalActorCapability]
    public async Task<IActionResult> ApprovalCapability([FromServices] IChangeTaskAuthorization authorization, CancellationToken cancellationToken)
        => Ok(new { currentSysUserCanApprove = await authorization.CanDecideModelAsync(cancellationToken) });

    [HttpGet("actiongovernance")]
    [ResourcePermission(ActionGovernancePolicyPermissions.Read)]
    public async Task<ActionResult<ActionGovernanceSettingsDto>> ActionGovernance(
        CancellationToken cancellationToken
    )
    {
        return Ok(await _tasks.GetActionGovernanceSettingsAsync(cancellationToken));
    }

    [HttpPut("actiongovernance/settings")]
    [ResourcePermission(ConfigurationPermissions.Read)]
    [ResourcePermission(ConfigurationPermissions.ManageGovernance)]
    public async Task<IActionResult> UpdateActionGovernanceSettings(
        [FromBody] PutActionGovernanceSettingsRequest request,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _tasks.UpdateActionGovernanceSettingsAsync(request, cancellationToken));
    }

    [HttpPatch("actiongovernance/settings")]
    [PartialUpdateBody(typeof(PutActionGovernanceSettingsRequest))]
    [ResourcePermission(ConfigurationPermissions.Read)]
    [ResourcePermission(ConfigurationPermissions.ManageGovernance)]
    public async Task<IActionResult> PatchActionGovernanceSettings([FromBody] System.Text.Json.JsonElement payload, CancellationToken cancellationToken)
        => ToActionResult(await _tasks.PatchActionGovernanceSettingsAsync(payload, cancellationToken));

    [HttpPost("actiongovernance/policies")]
    [ResourcePermission(ActionGovernancePolicyPermissions.Read)]
    [ResourcePermission(ActionGovernancePolicyPermissions.Create)]
    public async Task<ActionResult<ActionGovernancePolicyDto>> CreateActionGovernancePolicy(
        [FromBody] SaveActionGovernancePolicyRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await PolicyModel.CreateActionAsync(request, cancellationToken);
        return result.Status == UseCaseHttpStatus.Ok && result.Value is ActionGovernancePolicyDto policy
            ? CreatedAtAction(nameof(ActionGovernance), policy) : ToActionResult(result);
    }

    [HttpGet("actiongovernance/policies/{policyId}/structure-locks")]
    [ResourcePermission(ActionGovernancePolicyPermissions.Read)]
    public async Task<IActionResult> ActionPolicyStructureLocks(Guid policyId, CancellationToken cancellationToken)
        => ToActionResult(await PolicyModel.ReadApprovalStructureLocksAsync(policyId, false, cancellationToken));

    [HttpPut("actiongovernance/policies/{policyId}")]
    [ResourcePermission(ActionGovernancePolicyPermissions.Read)]
    [ResourcePermission(ActionGovernancePolicyPermissions.UpdateAttributes, ActionGovernancePolicyPermissions.Activate, ActionGovernancePolicyPermissions.Deactivate)]
    public async Task<IActionResult> UpdateActionGovernancePolicy(
        Guid policyId,
        [FromBody] PutActionGovernancePolicyRequest request,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await PolicyModel.UpdateActionAsync(policyId, request, cancellationToken));
    }

    [HttpPatch("actiongovernance/policies/{policyId}")]
    [PartialUpdateBody(typeof(PutActionGovernancePolicyRequest))]
    [ResourcePermission(ActionGovernancePolicyPermissions.Read)]
    [ResourcePermission(ActionGovernancePolicyPermissions.UpdateAttributes, ActionGovernancePolicyPermissions.Activate, ActionGovernancePolicyPermissions.Deactivate)]
    public async Task<IActionResult> PatchActionGovernancePolicy(Guid policyId,
        [FromBody] System.Text.Json.JsonElement payload, CancellationToken cancellationToken)
        => ToActionResult(await PolicyModel.PatchActionAsync(policyId, payload, cancellationToken));

    [HttpDelete("actiongovernance/policies/{policyId}")]
    [ResourcePermission(ActionGovernancePolicyPermissions.Read)]
    [ResourcePermission(ActionGovernancePolicyPermissions.Delete)]
    public async Task<IActionResult> DeleteActionGovernancePolicy(
        Guid policyId,
        CancellationToken cancellationToken
    )
    {
        var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
        return ToActionResult(await PolicyModel.DeleteAsync(nameof(ActionGovernancePolicy), policyId, reason, cancellationToken));
    }

    [HttpGet("agileexpirationpolicies")]
    [ResourcePermission(ConfigurationPermissions.Read)]
    public async Task<ActionResult<IReadOnlyList<AgileExpirationPolicyDto>>> AgileExpirationPolicies(
        CancellationToken cancellationToken
    )
    {
        return Ok(await _agileExpiration.GetPoliciesAsync(cancellationToken));
    }

    [HttpPut("agileexpirationpolicies/{sourceType}")]
    [ResourcePermission(ConfigurationPermissions.Read)]
    [ResourcePermission(ActionGovernancePolicyPermissions.ManageAgileExpiration)]
    public async Task<IActionResult> UpdateAgileExpirationDefault(
        string sourceType,
        [FromBody] PutAgileExpirationPolicyRequest request,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _agileExpiration.UpdatePolicyAsync(sourceType, null, request, cancellationToken));
    }

    [HttpPut("agileexpirationpolicies/{sourceType}/{sourceId}")]
    [ResourcePermission(ConfigurationPermissions.Read)]
    [ResourcePermission(ActionGovernancePolicyPermissions.ManageAgileExpiration)]
    public async Task<IActionResult> UpdateAgileExpirationOverride(
        string sourceType,
        Guid sourceId,
        [FromBody] PutAgileExpirationPolicyRequest request,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _agileExpiration.UpdatePolicyAsync(sourceType, sourceId, request, cancellationToken));
    }

    [HttpPatch("agileexpirationpolicies/{sourceType}")]
    [PartialUpdateBody(typeof(PutAgileExpirationPolicyRequest))]
    [ResourcePermission(ConfigurationPermissions.Read)]
    [ResourcePermission(ActionGovernancePolicyPermissions.ManageAgileExpiration)]
    public async Task<IActionResult> PatchAgileExpirationDefault(string sourceType, [FromBody] JsonElement payload, CancellationToken cancellationToken)
        => ToActionResult(await _agileExpiration.PatchPolicyAsync(sourceType, null, payload, cancellationToken));

    [HttpPatch("agileexpirationpolicies/{sourceType}/{sourceId}")]
    [PartialUpdateBody(typeof(PutAgileExpirationPolicyRequest))]
    [ResourcePermission(ConfigurationPermissions.Read)]
    [ResourcePermission(ActionGovernancePolicyPermissions.ManageAgileExpiration)]
    public async Task<IActionResult> PatchAgileExpirationOverride(string sourceType, Guid sourceId, [FromBody] JsonElement payload, CancellationToken cancellationToken)
        => ToActionResult(await _agileExpiration.PatchPolicyAsync(sourceType, sourceId, payload, cancellationToken));

    [HttpDelete("agileexpirationpolicies/{sourceType}/{sourceId}")]
    [ResourcePermission(ConfigurationPermissions.Read)]
    [ResourcePermission(ActionGovernancePolicyPermissions.ManageAgileExpiration)]
    public async Task<IActionResult> RemoveAgileExpirationOverride(
        string sourceType,
        Guid sourceId,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _agileExpiration.RemoveOverrideAsync(sourceType, sourceId, cancellationToken));
    }

    [HttpPost("{taskId}/extendexpiration")]
    public async Task<IActionResult> ExtendAgileExpiration(
        Guid taskId,
        [FromBody] ExtendAgileExpirationRequest request,
        CancellationToken cancellationToken
    )
    {
        return await ToActionResultWithPublishAsync(await _agileExpiration.ExtendAsync(taskId, request, cancellationToken), cancellationToken);
    }

    [HttpPost("{taskId}/acknowledgeexpiration")]
    [ResourcePermission(ChangeTaskPermissions.AcknowledgeAgileExpiration)]
    public async Task<IActionResult> AcknowledgeAgileExpiration(
        Guid taskId,
        CancellationToken cancellationToken
    )
    {
        return await ToActionResultWithPublishAsync(await _agileExpiration.AcknowledgeAsync(taskId, cancellationToken), cancellationToken);
    }

    [HttpPost("{taskId}/approve")]
    [SATAxis.Api.Security.AssignedApproval("Model", "taskId")]
    public async Task<IActionResult> Approve(
        Guid taskId,
        [FromBody] AccessChangeApprovalDecisionRequest? request,
        CancellationToken cancellationToken
    )
    {
        return await ToActionResultWithPublishAsync(await _tasks.ApproveAsync(taskId, request, cancellationToken), cancellationToken);
    }

    [HttpPost("{taskId}/reject")]
    [SATAxis.Api.Security.AssignedApproval("Model", "taskId")]
    public async Task<IActionResult> Reject(
        Guid taskId,
        [FromBody] AccessChangeApprovalDecisionRequest request,
        CancellationToken cancellationToken
    )
    {
        return await ToActionResultWithPublishAsync(await _tasks.RejectAsync(taskId, request, cancellationToken), cancellationToken);
    }

    [HttpPost("{taskId}/revert")]
    [SATAxis.Api.Security.ChangeTaskOperation(ChangeTaskAction.Withdraw)]
    public async Task<IActionResult> Revert(
        Guid taskId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            return await ToActionResultWithPublishAsync(await _tasks.RevertAsync(taskId, reason, cancellationToken), cancellationToken);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("apply")]
    [SATAxis.Api.Security.ChangeTaskOperation(ChangeTaskAction.Dispatch)]
    public async Task<IActionResult> ApplyNow(
        [FromBody] AccessChangeTaskSelectionRequest request,
        CancellationToken cancellationToken
    )
    {
        return await ToActionResultWithPublishAsync(await _tasks.ApplyNowAsync(request, cancellationToken), cancellationToken);
    }

    [HttpPost("schedule")]
    [SATAxis.Api.Security.ChangeTaskOperation(ChangeTaskAction.Dispatch)]
    public async Task<IActionResult> Schedule(
        [FromBody] ScheduleAccessChangeTaskRequest request,
        CancellationToken cancellationToken
    )
    {
        return await ToActionResultWithPublishAsync(await _tasks.ScheduleAsync(request, cancellationToken), cancellationToken);
    }

    [HttpPost("retryapplication/validate")]
    [SATAxis.Api.Security.ChangeTaskOperation(ChangeTaskAction.RetryDispatch)]
    public async Task<IActionResult> ValidateRetryApplications([FromBody] ValidateRetryApplicationsRequest request,
        CancellationToken cancellationToken)
        => ToActionResult(await _tasks.ValidateRetryApplicationsAsync(request, cancellationToken));

    [HttpPost("{taskId}/retryapplication")]
    [SATAxis.Api.Security.ChangeTaskOperation(ChangeTaskAction.RetryDispatch)]
    public async Task<IActionResult> RetryApplication(Guid taskId, [FromBody] RetryModelApplicationRequest request,
        CancellationToken cancellationToken)
        => await ToActionResultWithPublishAsync(await _tasks.RetryApplicationAsync(taskId, request, cancellationToken), cancellationToken);

    [HttpPost("{taskId}/retrydispatch")]
    [SATAxis.Api.Security.ChangeTaskOperation(ChangeTaskAction.RetryDispatch)]
    public async Task<IActionResult> RetryDispatch(
        Guid taskId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            return await ToActionResultWithPublishAsync(await _tasks.RetryDispatchAsync(taskId, cancellationToken, reason), cancellationToken);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    private async Task<ObjectResult> ToActionResultWithPublishAsync(
        UseCaseResponse response,
        CancellationToken cancellationToken)
    {
        if ((int)response.Status < StatusCodes.Status400BadRequest && _realtime is not null)
        {
            var tasks = response.Value switch
            {
                AccessChangeTaskDto task => [task],
                IEnumerable<AccessChangeTaskDto> taskList => taskList.ToArray(),
                _ => []
            };
            var changes = tasks
                .Select(task => GovernedRealtimeEntityTypes.TryNormalize(task.EntityType, out var entityType)
                    ? task.Executor == "Api"
                        ? GovernedOperationRealtimeChangeDto.ListComposition(entityType)
                        : GovernedOperationRealtimeChangeDto.OperationalState(task.Id, entityType)
                    : null)
                .OfType<GovernedOperationRealtimeChangeDto>()
                .Append(GovernedOperationRealtimeChangeDto.ListComposition("AccessChangeTask"))
                .ToArray();
            await _realtime.PublishAsync(changes, cancellationToken);
        }
        return ToActionResult(response);
    }

    private ObjectResult ToActionResult(
        UseCaseResponse response
    )
    {
        return StatusCode((int)response.Status, response.Value);
    }
}
