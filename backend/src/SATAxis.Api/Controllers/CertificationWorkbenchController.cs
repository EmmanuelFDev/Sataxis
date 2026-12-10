using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.OpenApi;
using SATAxis.Application.Common;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/certificationworkbench")]
[ResourcePermission(CertificationCampaignPermissions.Read, CertificationCampaignRunPermissions.Read)]
public sealed class CertificationWorkbenchController : ControllerBase
{
    private static readonly JsonSerializerOptions WorkbenchJsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
    private readonly ICertificationWorkbenchApplicationService _workbench;
    private readonly ICertificationScopeResolver _scopeResolver;

    public CertificationWorkbenchController(
        ICertificationWorkbenchApplicationService workbench,
        ICertificationScopeResolver scopeResolver
    )
    {
        _workbench = workbench;
        _scopeResolver = scopeResolver;
    }

    [HttpGet("summary")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    public Task<IActionResult> Summary(
        CancellationToken cancellationToken
    )
    {
        return ExecuteAsync(_workbench.GetSummaryAsync(cancellationToken));
    }

    [HttpGet("catalog")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    public Task<IActionResult> Catalog(
        CancellationToken cancellationToken
    )
    {
        return ExecuteAsync(_workbench.GetCatalogAsync(cancellationToken));
    }


    [HttpPost("scopeoptions")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [SATAxis.Api.Middleware.CancellableQuery]
    public async Task<IActionResult> ScopeOptions(
        [FromBody] CertificationScopeOptionsRequest request,
        CancellationToken cancellationToken
    )
    {
        return Ok(await _scopeResolver.SearchOptionsAsync(request, cancellationToken));
    }

    [HttpPost("scoperesolve")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [SATAxis.Api.Middleware.CancellableQuery]
    public async Task<IActionResult> ScopeResolve(
        [FromBody] IReadOnlyList<CertificationScopeDimension> dimensions,
        CancellationToken cancellationToken
    )
    {
        return Ok(await _scopeResolver.ResolveAsync(dimensions, cancellationToken));
    }

    [HttpPost("preview")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [ResourcePermission(CertificationCampaignPermissions.Preview)]
    [SATAxis.Api.Middleware.CancellableQuery]
    public Task<IActionResult> Preview(
        [FromBody] JsonElement payload,
        CancellationToken cancellationToken
    )
    {
        PublicIdentifierInputValidator.RejectNumericEntityIdentifiers(payload);
        return ExecuteAsync(_workbench.PreviewAsync(payload, cancellationToken));
    }

    [HttpPost("draft")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [ResourcePermission(CertificationCampaignPermissions.Create)]
    public Task<IActionResult> SaveDraft(
        [FromBody] CertificationCampaignDraftRequest request,
        CancellationToken cancellationToken
    )
    {
        return ExecuteAsync(_workbench.SaveDraftAsync(ToPayload(request), cancellationToken));
    }

    [HttpGet("campaigns/{id}/edit")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    public Task<IActionResult> GetDraftForEdit(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return ExecuteAsync(_workbench.GetDraftForEditAsync(id, cancellationToken));
    }

    [HttpGet("campaigns/{id}/clone")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [ResourcePermission(CertificationCampaignPermissions.Create)]
    public Task<IActionResult> GetCampaignForClone(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return ExecuteAsync(_workbench.GetCampaignForCloneAsync(id, cancellationToken));
    }

    [HttpPut("campaigns/{id}/draft")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [ResourcePermission(CertificationCampaignPermissions.UpdateAttributes)]
    public Task<IActionResult> UpdateDraft(
        Guid id,
        [FromBody] PutCertificationCampaignDraftRequest request,
        CancellationToken cancellationToken
    )
    {
        return ExecuteAsync(_workbench.UpdateDraftAsync(id, JsonSerializer.SerializeToElement(request, new JsonSerializerOptions(JsonSerializerDefaults.Web)), cancellationToken));
    }

    [HttpPatch("campaigns/{id}/draft")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [ResourcePermission(CertificationCampaignPermissions.UpdateAttributes)]
    [PartialUpdateBody(typeof(PutCertificationCampaignDraftRequest))]
    public Task<IActionResult> PatchDraft(Guid id, [FromBody] JsonElement payload, CancellationToken cancellationToken)
        => ExecuteAsync(_workbench.PatchDraftAsync(id, payload, cancellationToken));

    [HttpPost("campaigns/{id}/clone")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [ResourcePermission(CertificationCampaignPermissions.Create)]
    public Task<IActionResult> CloneAsDraft(
        Guid id,
        [FromBody] CertificationCampaignDraftRequest request,
        CancellationToken cancellationToken
    )
    {
        return ExecuteAsync(_workbench.CloneAsDraftAsync(id, ToPayload(request), cancellationToken));
    }

    [HttpPost("campaigns/{id}/run")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [ResourcePermission(CertificationCampaignPermissions.RunManually)]
    public Task<IActionResult> RunDraft(Guid id, [FromBody] CertificationCampaignRecurrenceControlRequest request,
        CancellationToken cancellationToken)
        => ExecuteAsync(_workbench.RunDraftAsync(id, request.RowVersion, request.Reason, cancellationToken));

    [HttpPost("campaigns/{id}/schedule")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [ResourcePermission(CertificationCampaignPermissions.Schedule)]
    public Task<IActionResult> ScheduleDraft(
        Guid id,
        [FromBody] CertificationCampaignInitialScheduleRequest request,
        CancellationToken cancellationToken
    )
    {
        return ExecuteAsync(_workbench.ScheduleDraftAsync(id, ToPayload(request), cancellationToken));
    }

    [HttpPut("campaigns/{id}/schedule")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [ResourcePermission(CertificationCampaignPermissions.Schedule)]
    public Task<IActionResult> ReprogramScheduled(
        Guid id,
        [FromBody] PutCertificationCampaignScheduleRequest request,
        CancellationToken cancellationToken
    )
    {
        return ExecuteAsync(_workbench.ReprogramScheduledAsync(id, JsonSerializer.SerializeToElement(request, new JsonSerializerOptions(JsonSerializerDefaults.Web)), cancellationToken));
    }

    [HttpPost("campaigns/{id}/cancel")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [ResourcePermission(CertificationCampaignPermissions.CancelSchedule)]
    public Task<IActionResult> CancelScheduled(
        Guid id,
        [FromBody] CertificationCampaignCancelRequest request,
        CancellationToken cancellationToken
    )
    {
        return ExecuteAsync(_workbench.CancelScheduledAsync(id, ToPayload(request), cancellationToken));
    }

    [HttpPost("campaigns/{id}/recurrence/pause")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [ResourcePermission(CertificationCampaignPermissions.PauseSchedule)]
    public Task<IActionResult> PauseRecurrence(
        Guid id,
        [FromBody] CertificationCampaignRecurrenceControlRequest request,
        CancellationToken cancellationToken
    )
    {
        return ExecuteAsync(_workbench.PauseRecurrenceAsync(id, ToPayload(request), cancellationToken));
    }

    [HttpPost("campaigns/{id}/recurrence/resume")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [ResourcePermission(CertificationCampaignPermissions.ResumeSchedule)]
    public Task<IActionResult> ResumeRecurrence(
        Guid id,
        [FromBody] CertificationCampaignRecurrenceControlRequest request,
        CancellationToken cancellationToken
    )
    {
        return ExecuteAsync(_workbench.ResumeRecurrenceAsync(id, ToPayload(request), cancellationToken));
    }

    [HttpPost("campaigns/{id}/recurrence/cancel")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [ResourcePermission(CertificationCampaignPermissions.CancelSchedule)]
    public Task<IActionResult> CancelRecurrence(
        Guid id,
        [FromBody] CertificationCampaignRecurrenceControlRequest request,
        CancellationToken cancellationToken
    )
    {
        return ExecuteAsync(_workbench.CancelRecurrenceAsync(id, ToPayload(request), cancellationToken));
    }

    [HttpPost("runs/{runId}/pause")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    [ResourcePermission(CertificationCampaignRunPermissions.Pause)]
    public Task<IActionResult> PauseRun(Guid runId, [FromBody] CertificationRunControlRequest request, CancellationToken cancellationToken)
        => ExecuteAsync(_workbench.PauseRunAsync(runId, request, cancellationToken));

    [HttpPost("runs/{runId}/resume")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    [ResourcePermission(CertificationCampaignRunPermissions.Resume)]
    public Task<IActionResult> ResumeRun(Guid runId, [FromBody] CertificationRunControlRequest request, CancellationToken cancellationToken)
        => ExecuteAsync(_workbench.ResumeRunAsync(runId, request, cancellationToken));

    [HttpPost("runs/{runId}/cancel")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    [ResourcePermission(CertificationCampaignRunPermissions.Cancel)]
    public Task<IActionResult> CancelRun(Guid runId, [FromBody] CertificationRunControlRequest request, CancellationToken cancellationToken)
        => ExecuteAsync(_workbench.CancelRunAsync(runId, request, cancellationToken));

    [HttpPost("runs/{runId}/verify")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    [ResourcePermission(CertificationCampaignRunPermissions.Verify)]
    public Task<IActionResult> VerifyRun(
        Guid runId,
        [FromBody] CertificationCampaignRunVerificationRequest request,
        CancellationToken cancellationToken
    )
    {
        return ExecuteAsync(_workbench.VerifyRunAsync(runId, ToPayload(request), cancellationToken));
    }

    [HttpPost("run")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [ResourcePermission(CertificationCampaignPermissions.RunManually)]
    public Task<IActionResult> Run(
        [FromBody] JsonElement payload,
        CancellationToken cancellationToken
    )
    {
        PublicIdentifierInputValidator.RejectNumericEntityIdentifiers(payload);
        return ExecuteAsync(_workbench.RunAsync(payload, cancellationToken));
    }

    [HttpPost("schedule")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [ResourcePermission(CertificationCampaignPermissions.Schedule)]
    public Task<IActionResult> Schedule(
        [FromBody] JsonElement payload,
        CancellationToken cancellationToken
    )
    {
        PublicIdentifierInputValidator.RejectNumericEntityIdentifiers(payload);
        return ExecuteAsync(_workbench.ScheduleAsync(payload, cancellationToken));
    }

    [HttpGet("campaigns/table")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    public Task<IActionResult> CampaignTable([FromQuery] CertificationCampaignTableQuery query,CancellationToken cancellationToken)
        => ExecuteAsync(_workbench.GetCampaignTableAsync(query,cancellationToken));

    [HttpGet("campaigns")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    public Task<IActionResult> Campaigns(
        CancellationToken cancellationToken
    )
    {
        return ExecuteAsync(_workbench.GetCampaignsAsync(cancellationToken));
    }

    [HttpGet("campaigns/{id}/detail")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    public Task<IActionResult> CampaignDetail(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return ExecuteAsync(_workbench.GetCampaignDetailAsync(id, cancellationToken));
    }

    [HttpGet("accessdeviations")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    [ResourcePermission(AccessDeviationPermissions.Read)]
    public Task<IActionResult> AccessDeviations(
        CancellationToken cancellationToken
    )
    {
        return ExecuteAsync(_workbench.GetAccessDeviationsAsync(cancellationToken));
    }

    private async Task<IActionResult> ExecuteAsync(
        Task<UseCaseResponse> operation
    )
    {
        var response = await operation;
        return StatusCode((int)response.Status, response.Value);
    }

    private static JsonElement ToPayload(
        CertificationCampaignDraftRequest request
    )
    {
        return JsonSerializer.SerializeToElement(request, WorkbenchJsonOptions);
    }

    private static JsonElement ToPayload<TRequest>(
        TRequest request
    )
    {
        return JsonSerializer.SerializeToElement(request, WorkbenchJsonOptions);
    }
}
