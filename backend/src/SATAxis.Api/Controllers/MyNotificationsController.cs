using SATAxis.Application.Auth;
using SATAxis.Application.Abstractions;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Services;
using SATAxis.Application.Notifications;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/mynotifications")]
[Authorize]
[SATAxis.Api.Security.PersonalNotificationAccess]
public sealed class MyNotificationsController(
    IUserNotificationCenterService service,
    NotificationRealtimeNotifier? realtime = null) : ControllerBase
{
    [HttpGet("inbox")]
    public async Task<IActionResult> Inbox([FromQuery] NotificationListRequest query, CancellationToken ct) => Ok(await service.ListAsync(query, true, ct));

    [HttpGet("history")]
    public async Task<IActionResult> History([FromQuery] NotificationListRequest query, CancellationToken ct) => Ok(await service.ListAsync(query, false, ct));

    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken ct) => Ok(await service.SummaryAsync(ct));

    [HttpPost("operationresults")]
    [SATAxis.Api.Middleware.CancellableQuery]
    public async Task<IActionResult> OperationResults(OperationNotificationRequest request, CancellationToken ct)
        => Ok(await service.OperationResultsAsync(request, ct));

    [HttpGet("{id}")]
    public async Task<IActionResult> Detail(Guid id, CancellationToken ct)
    {
        var result = await service.DetailAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("events/{occurrenceId}/link")]
    public async Task<IActionResult> EventLink(Guid occurrenceId, CancellationToken ct)
        => Ok(new { notificationId = await service.ResolveOccurrenceAsync(occurrenceId, ct) });

    [HttpPost("{id}/read")]
    public async Task<IActionResult> Read(Guid id, NotificationStateRequest request, CancellationToken ct)
    {
        var result = await service.SetStateAsync(id, request.Value, false, ct);
        if (result is not null && realtime is not null) await realtime.PublishAsync(ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("{id}/archive")]
    public async Task<IActionResult> Archive(Guid id, NotificationStateRequest request, CancellationToken ct)
    {
        var result = await service.SetStateAsync(id, request.Value, true, ct);
        if (result is not null && realtime is not null) await realtime.PublishAsync(ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("bulk")]
    public async Task<IActionResult> Bulk(NotificationBulkRequest request, CancellationToken ct)
    {
        var result = await service.ApplyBulkAsync(request, ct);
        if (result.Modified > 0 && realtime is not null) await realtime.PublishAsync(ct);
        return Ok(result);
    }

    [HttpGet("bulk/{id}")]
    public async Task<IActionResult> BulkStatus(Guid id, CancellationToken ct)
    {
        var result = await service.GetBulkAsync(id, ct);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("approvers")]
    public async Task<IActionResult> Approvers([FromServices] IResourcePermissionEvaluator permissions,
        [FromQuery] string? search, [FromQuery] string? purpose, [FromQuery] string type = "All",
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25, CancellationToken ct = default)
    {
        var (read, create, update) = purpose switch
        {
            "model-policy" => (ActionGovernancePolicyPermissions.Read, ActionGovernancePolicyPermissions.Create, ActionGovernancePolicyPermissions.UpdateAttributes),
            "access-policy" => (AccessGovernancePolicyPermissions.Read, AccessGovernancePolicyPermissions.Create, AccessGovernancePolicyPermissions.UpdateAttributes),
            "scheduled-report" => (ScheduledJobPermissions.Read, ScheduledJobPermissions.Create, ScheduledJobPermissions.UpdateAttributes),
            _ => ("", "", "")
        };
        if (read.Length == 0) return BadRequest(new { error = "Indique el editor que consulta los candidatos." });
        await permissions.RequireAsync([read], ct);
        var grants = await permissions.ReadCurrentAsync(ct);
        if (!grants.Contains(create) && !grants.Contains(update)) return Forbid();
        return Ok(await service.SearchApproversAsync(search, purpose == "scheduled-report" ? "User" : type, page, pageSize, ct));
    }

    [HttpGet("settings")]
    [ResourcePermission(NotificationAdministrationPermissions.ManageSettings)]
    public async Task<IActionResult> Settings(CancellationToken ct) => Ok(await service.GetSettingsAsync(ct));

    [HttpPost("approverselection")]
    [ResourcePermission(ScheduledJobPermissions.Read)]
    [SATAxis.Api.Middleware.CancellableQuery]
    public async Task<IActionResult> ApproverSelection(ApproverSelectionRequest request, CancellationToken ct) => Ok(await service.ApproverSelectionAsync(request, ct));

    [HttpPut("settings")]
    [ResourcePermission(NotificationAdministrationPermissions.ManageSettings)]
    public async Task<IActionResult> Settings(PutNotificationSettingsRequest settings, CancellationToken ct) => Ok(await service.SaveSettingsAsync(settings, ct));
}
