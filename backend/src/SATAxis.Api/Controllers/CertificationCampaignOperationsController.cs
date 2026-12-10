using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Services;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/certificationcampaigns")]
[ResourcePermission(CertificationCampaignPermissions.Read, CertificationCampaignRunPermissions.Read)]
public sealed class CertificationCampaignOperationsController : ControllerBase
{
    private readonly ICertificationCampaignApplicationService _campaigns;
    private readonly IExecutionQueueService _queue;
    private readonly GovernedOperationsRealtimeNotifier? _realtime;
    private readonly ICertificationWorkbenchApplicationService? _workbench;

    public CertificationCampaignOperationsController(
        ICertificationCampaignApplicationService campaigns,
        IExecutionQueueService queue,
        GovernedOperationsRealtimeNotifier? realtime = null,
        ICertificationWorkbenchApplicationService? workbench = null
    )
    {
        _campaigns = campaigns;
        _queue = queue;
        _realtime = realtime;
        _workbench = workbench;
    }

    [HttpGet("eligibleowners")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    public async Task<ActionResult<IReadOnlyList<CertificationOwnerOption>>> EligibleOwners(
        CancellationToken cancellationToken
    )
    {
        return Ok(await _campaigns.ListEligibleOwnersAsync(cancellationToken));
    }

    [HttpGet("operational")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    public async Task<ActionResult<IReadOnlyList<CertificationCampaignSummary>>> Operational(
        CancellationToken cancellationToken
    )
    {
        return Ok(await _campaigns.ListOperationalAsync(cancellationToken));
    }

    [HttpGet("executions")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationCampaignExecutionPage>> Executions(
        [FromQuery] DateTimeOffset? startedFrom = null,
        [FromQuery] DateTimeOffset? startedToExclusive = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken cancellationToken = default,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null,
        [FromQuery] string? verification = null,
        [FromQuery] string? hasDeviations = null,
        [FromQuery] string? hasIncidents = null
    )
    {
        if (startedFrom.HasValue && startedToExclusive.HasValue && startedFrom.Value >= startedToExclusive.Value)
        {
            return BadRequest(new { message = "La fecha inicial debe ser anterior a la fecha final del rango de ejecuciones." });
        }

        try
        {
            return Ok(await _campaigns.ListRunsAsync(
                startedFrom,
                startedToExclusive,
                page,
                pageSize,
                cancellationToken,
                sortBy,
                sortDir,
                search,
                status,
                verification,
                hasDeviations,
                hasIncidents));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("runs/{runId}")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationCampaignRunResult>> Run(
        Guid runId,
        CancellationToken cancellationToken
    )
    {
        var result = await _campaigns.GetRunAsync(runId, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("runs/{runId}/events")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<PagedResult<CertificationRunEventView>>> RunEvents(
        Guid runId, [FromQuery] int page = 1, [FromQuery] int pageSize = 100,
        CancellationToken cancellationToken = default)
    {
        var result = await _campaigns.GetRunEventsAsync(runId, page, pageSize, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("runs/{runId}/header")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationCampaignRunHeaderResult>> RunHeader(
        Guid runId,CancellationToken cancellationToken)
    {
        var result=await _campaigns.GetRunHeaderAsync(runId,cancellationToken);
        return result is null?NotFound():Ok(result);
    }

    [HttpGet("runs/{runId}/coverage")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationRunCoveragePage>> RunCoverage(
        Guid runId, [FromQuery] string dimension = "platform", [FromQuery] int page = 1,
        [FromQuery] int pageSize = 5, [FromQuery] string search = "", [FromQuery] string sortBy = "label",
        [FromQuery] string sortDir = "asc", CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _campaigns.GetRunCoverageAsync(runId,
                new(dimension, page, pageSize, search, sortBy, sortDir), cancellationToken);
            return result is null ? NotFound() : Ok(result);
        }
        catch (ArgumentException error) { return BadRequest(new { message = error.Message }); }
    }

    [HttpGet("runs/{runId}/findings")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationRunFindingPage>> RunFindings(Guid runId,
        [FromQuery] int page=1,[FromQuery] int pageSize=50,[FromQuery] string search="",[FromQuery] string category="all",
        [FromQuery] string criticality="all",[FromQuery] Guid? applicationId=null,[FromQuery] string status="all",
        [FromQuery] string grouping="type",[FromQuery] string sortBy="person",[FromQuery] string sortDir="asc",
        [FromQuery] Guid? personId=null,
        CancellationToken cancellationToken=default)
    {
        try
        {
            var result=await _campaigns.GetRunFindingsAsync(runId,new(page,pageSize,search,category,criticality,applicationId,status,grouping,sortBy,sortDir,personId),cancellationToken);
            return result is null?NotFound():Ok(result);
        }
        catch(ArgumentException error) { return BadRequest(new{message=error.Message}); }
    }

    [HttpGet("runs/{runId}/incidents")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationRunIncidentPage>> RunIncidents(
        Guid runId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string search = "", [FromQuery] string reason = "all", [FromQuery] string accessFilter = "all",
        [FromQuery] string sortBy = "", [FromQuery] string sortDir = "asc", CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _campaigns.GetRunIncidentsAsync(runId,
                new(page, pageSize, search, reason, accessFilter, sortBy, sortDir), cancellationToken);
            return result is null ? NotFound() : Ok(result);
        }
        catch (ArgumentException error) { return BadRequest(new { message = error.Message }); }
    }

    [HttpGet("runs/{runId}/incident-groups")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationRunIncidentGroupPage>> IncidentGroups(Guid runId,
        [FromQuery] int page=1,[FromQuery] int pageSize=20,CancellationToken cancellationToken=default,
        [FromQuery] string sortBy="",[FromQuery] string sortDir="asc")
    {
        var result=await _campaigns.GetRunIncidentGroupsAsync(runId,page,pageSize,cancellationToken,sortBy,sortDir);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("runs/{runId}/incidents/{incidentId}/deviations")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationIncidentDeviationPage>> IncidentDeviations(
        Guid runId, string incidentId, [FromQuery] Guid rootItemId, [FromQuery] int page=1,
        [FromQuery] int pageSize=20, CancellationToken cancellationToken=default)
    {
        if (rootItemId==Guid.Empty || incidentId.Length!=64 || !incidentId.All(Uri.IsHexDigit))
            return BadRequest(new { message="Debe indicar la incidencia y su Ítem origen válidos." });
        var result=await _campaigns.GetRunIncidentDeviationsAsync(runId,rootItemId,incidentId.ToLowerInvariant(),page,pageSize,cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("runs/{runId}/incidents/{incidentId}/accesses")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationIncidentAccessPage>> IncidentAccesses(
        Guid runId,string incidentId,[FromQuery] Guid rootItemId,[FromQuery] int page=1,[FromQuery] int pageSize=20,
        [FromQuery] string search="",[FromQuery] string resultFilter="all",[FromQuery] string sortBy="",
        [FromQuery] string sortDir="asc",CancellationToken cancellationToken=default)
    {
        if(rootItemId==Guid.Empty || incidentId.Length!=64 || !incidentId.All(Uri.IsHexDigit))
            return BadRequest(new { message="Debe indicar la incidencia y su Ítem origen válidos." });
        try
        {
            var result=await _campaigns.GetRunIncidentAccessesAsync(runId,rootItemId,incidentId.ToLowerInvariant(),
                new(page,pageSize,search,resultFilter,sortBy,sortDir),cancellationToken);
            return result is null ? NotFound() : Ok(result);
        }
        catch(ArgumentException error){return BadRequest(new { message=error.Message });}
    }

    [HttpGet("runs/{runId}/items/{itemId}")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationEvaluation>> RunItem(
        Guid runId, Guid itemId, CancellationToken cancellationToken)
    {
        var result = await _campaigns.GetRunItemAsync(runId, itemId, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("runs/{runId}/progress")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationCampaignRunProgressResult>> RunProgress(Guid runId,CancellationToken cancellationToken)
    {
        var result=await _campaigns.GetRunProgressAsync(runId,cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("runs/{runId}/live")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationCampaignRunLiveResult>> LiveRun(
        Guid runId,
        CancellationToken cancellationToken
    )
    {
        var result = await _campaigns.GetRunLiveAsync(runId, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("{campaignId}/runs/latest")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationCampaignRunSummary?>> LatestRunForCampaign(
        Guid campaignId,
        [FromQuery] DateTimeOffset? startedAfter = null,
        CancellationToken cancellationToken = default
    )
    {
        var result = await _campaigns.GetLatestRunForCampaignAsync(
            campaignId,
            startedAfter,
            cancellationToken);
        return Ok(result);
    }

    [HttpGet("runs/{runId}/unclassifiedaccesses")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationUnclassifiedExternalAccessPage>> UnclassifiedAccesses(
        Guid runId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] Guid? connectorId = null,
        CancellationToken cancellationToken = default,
        [FromQuery] Guid? personId = null,
        [FromQuery] string? nodeKey = null
    )
    {
        if (!string.IsNullOrWhiteSpace(nodeKey) && !personId.HasValue)
            return BadRequest("El tramo de Jerarquía requiere identificar la Identidad.");
        var result = await _campaigns.GetUnclassifiedExternalAccessesAsync(runId, page, pageSize, connectorId,
            cancellationToken, personId, nodeKey);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("runs/{runId}/hierarchy")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationHierarchyNodePage>> Hierarchy(
        Guid runId,
        [FromQuery] string parentKey = "",
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string applicationKey = "",
        CancellationToken cancellationToken = default
    )
    {
        var result = await _campaigns.GetHierarchyAsync(
            runId,
            new CertificationHierarchyQuery(parentKey, page, pageSize, applicationKey),
            cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("runs/{runId}/hierarchy/search")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationHierarchyPersonSearchPage>> SearchHierarchyPeople(
        Guid runId,
        [FromQuery] string query = "",
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken cancellationToken = default
    )
    {
        var result = await _campaigns.SearchHierarchyPersonRoutesAsync(
            runId,
            query,
            page,
            pageSize,
            cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("runs/{runId}/hierarchy/orphanaccounts")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationHierarchyOrphanAccountPage>> HierarchyOrphanAccounts(
        Guid runId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        var result = await _campaigns.GetHierarchyOrphanAccountsAsync(
            runId,
            page,
            pageSize,
            cancellationToken,
            sortBy,
            sortDir);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("runs/{runId}/hierarchy/nodes/{nodeKey}/persons/{personPublicId}/accesses")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationHierarchyPersonAccessDetail>> HierarchyPersonAccesses(
        Guid runId,
        string nodeKey,
        Guid personPublicId,
        CancellationToken cancellationToken
    )
    {
        var result = await _campaigns.GetHierarchyPersonAccessDetailAsync(
            runId,
            nodeKey,
            personPublicId,
            cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("runs/{runId}/items/{itemId}/annotations")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<IReadOnlyList<CertificationItemAnnotationView>>> ItemAnnotations(
        Guid runId,
        Guid itemId,
        CancellationToken cancellationToken
    )
    {
        var result = await _campaigns.GetItemAnnotationsAsync(runId, itemId, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("runs/{runId}/items/{itemId}/annotations")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    [ResourcePermission(CertificationCampaignRunPermissions.Annotate)]
    [Consumes("multipart/form-data")]
    public async Task<ActionResult<CertificationItemAnnotationView>> AddItemAnnotation(
        Guid runId,
        Guid itemId,
        [FromForm] string? comment,
        IFormFile? file,
        CancellationToken cancellationToken
    )
    {
        byte[]? fileContent = null;
        if (file is not null)
        {
            await using var stream = new MemoryStream();
            await file.CopyToAsync(stream, cancellationToken);
            fileContent = stream.ToArray();
        }
        var request = new CertificationItemAnnotationRequest(
            comment ?? string.Empty,
            file?.FileName,
            file?.ContentType,
            fileContent);
        var result = await _campaigns.AddItemAnnotationAsync(runId, itemId, request, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("runs/{runId}/items/{itemId}/annotations/{annotationNumber:int:min(1)}/attachment")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<IActionResult> ItemAnnotationAttachment(
        Guid runId,
        Guid itemId,
        int annotationNumber,
        CancellationToken cancellationToken
    )
    {
        var result = await _campaigns.GetItemAnnotationAttachmentAsync(
            runId,
            itemId,
            annotationNumber,
            cancellationToken);
        return result is null
            ? NotFound()
            : File(result.Content, result.ContentType, result.FileName);
    }

    [HttpGet("runs/{runId}/persons")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationPersonResultPage>> Persons(
        Guid runId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        [FromQuery] string search = "",
        [FromQuery] string status = "",
        [FromQuery] string sortBy = "",
        [FromQuery] string sortDir = "asc",
        [FromQuery] bool excludeIncomplete = false,
        CancellationToken cancellationToken = default
    )
    {
        var result = await _campaigns.GetPersonResultsAsync(
            runId,
            new CertificationPersonResultQuery(page, pageSize, search, status, sortBy, sortDir, excludeIncomplete),
            cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("runs/{runId}/persons/{personId}/access-page")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationPersonAccessPage>> PersonAccessPage(Guid runId,Guid personId,
        [FromQuery] CertificationPersonReadQuery query,[FromQuery] string? nodeKey=null,CancellationToken cancellationToken=default)
    {
        var result=await _campaigns.GetPersonAccessPageAsync(runId,personId,query,nodeKey,cancellationToken);
        return result is null?NotFound():Ok(result);
    }

    [HttpGet("runs/{runId}/persons/{personId}/findings")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationRunFindingPage>> PersonFindings(Guid runId,Guid personId,
        [FromQuery] CertificationRunFindingQuery query,[FromQuery] string? nodeKey=null,CancellationToken cancellationToken=default)
    {
        var result=await _campaigns.GetPersonFindingsPageAsync(runId,personId,query,nodeKey,cancellationToken);
        return result is null?NotFound():Ok(result);
    }

    [HttpGet("runs/{runId}/persons/{personId}/summary")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationPersonReadSummary>> PersonReadSummary(Guid runId,Guid personId,
        [FromQuery] string? nodeKey=null,CancellationToken cancellationToken=default)
    {
        var result=await _campaigns.GetPersonReadSummaryAsync(runId,personId,nodeKey,cancellationToken);
        return result is null?NotFound():Ok(result);
    }

    [HttpGet("runs/{runId}/persons/{personId}/incidents")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationPersonIncidentPage>> PersonIncidents(Guid runId,Guid personId,
        [FromQuery] CertificationPersonIncidentQuery query,[FromQuery] string? nodeKey=null,CancellationToken cancellationToken=default)
    {
        var result=await _campaigns.GetPersonIncidentsPageAsync(runId,personId,query,nodeKey,cancellationToken);
        return result is null?NotFound():Ok(result);
    }

    [HttpGet("runs/{runId}/persons/{personId}/accesses")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationPersonAccessDetail>> PersonAccesses(
        Guid runId,
        Guid personId,
        CancellationToken cancellationToken
    )
    {
        var result = await _campaigns.GetPersonAccessDetailAsync(runId, personId, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("runs/latest")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<IActionResult> Latest(
        CancellationToken cancellationToken
    )
    {
        var result = await _campaigns.GetLatestRunAsync(cancellationToken);
        return result is null
            ? Ok(new
            {
                status = "Idle",
                run = (object?)null,
                evaluations = Array.Empty<object>(),
                accessDeviations = Array.Empty<object>(),
                accessRemediationTasks = Array.Empty<object>(),
                events = Array.Empty<string>()
            })
            : Ok(result);
    }

    [HttpGet("{campaignId}/detail")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    public async Task<IActionResult> Detail(
        Guid campaignId,
        CancellationToken cancellationToken
    )
    {
        var result = await _campaigns.GetCampaignDetailAsync(campaignId, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

[HttpPost("{campaignId}/execute")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    [ResourcePermission(CertificationCampaignRunPermissions.ExecuteAgain)]
    [ProducesResponseType(typeof(CertificationCampaignExecutionSubmissionResponse), StatusCodes.Status202Accepted)]
    public async Task<ActionResult<ExecutionQueueItemDto>> Execute(
        Guid campaignId,
        [FromBody] JsonElement request,
        CancellationToken cancellationToken
    )
    {
        var reason = request.ValueKind == JsonValueKind.Object
            && request.TryGetProperty("reason", out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
        var response = await (_workbench ?? throw new InvalidOperationException("No está disponible el gobierno de ejecución de Campañas."))
            .ExecuteManuallyAsync(campaignId, reason, cancellationToken);
        return ToActionResult(response);
    }

    [HttpPost("runs/{runId}/exceptions")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    [ResourcePermission(CertificationCampaignRunPermissions.GrantExceptions)]
    [ResourcePermission(AccessPolicyExceptionPermissions.Read)]
    [ResourcePermission(AccessPolicyExceptionPermissions.Grant)]
    public async Task<ActionResult<CertificationExceptionResult>> CreateExceptions(
        Guid runId,
        [FromBody] CertificationExceptionRequest request,
        CancellationToken cancellationToken
    )
    {
        return Ok(await _campaigns.CreateExceptionsAsync(runId, request, cancellationToken));
    }

    [HttpPost("runs/{runId}/retryfailedsources")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    [ResourcePermission(CertificationCampaignRunPermissions.RetryFailedSources)]
    public async Task<ActionResult<ExecutionQueueItemDto>> RetryFailedSources(
        Guid runId,
        [FromBody] CertificationRunActionRequest request,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(await _campaigns.RequestRetryFailedSourcesAsync(runId, request.OperationReason, _queue, cancellationToken));
    }

    [HttpGet("runs/{runId}/remediate/preview")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    [ResourcePermission(CertificationCampaignRunPermissions.Remediate)]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    public async Task<ActionResult<CertificationRemediationBatchPreview>> PreviewRemediationBatch(Guid runId, CancellationToken cancellationToken)
    {
        var preview = await _campaigns.PreviewRemediationBatchAsync(runId, cancellationToken);
        return preview is null ? NotFound() : Ok(preview);
    }

    [HttpPost("runs/{runId}/remediate")]
    [ResourcePermission(CertificationCampaignRunPermissions.Read)]
    [ResourcePermission(CertificationCampaignRunPermissions.Remediate)]
    public async Task<ActionResult<ExecutionQueueItemDto>> Remediate(
        Guid runId,
        [FromBody] CertificationRemediationBatchRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await _campaigns.RequestRemediateRunAsync(runId, request, _queue, cancellationToken);
        if ((int)result.Status < StatusCodes.Status400BadRequest && _realtime is not null)
            await _realtime.PublishRowChangedAsync(
                nameof(CertificationCampaignRun),
                runId,
                cancellationToken);
        return ToActionResult(result);
    }

    [HttpDelete("{campaignId}")]
    [ResourcePermission(CertificationCampaignPermissions.Read)]
    [ResourcePermission(CertificationCampaignPermissions.Delete)]
    public async Task<IActionResult> DeleteCampaign(
        Guid campaignId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _campaigns.DeleteCampaignAsync(campaignId, cancellationToken, reason);
            if ((int)response.Status < StatusCodes.Status400BadRequest && _realtime is not null)
                await _realtime.PublishListCompositionAsync(
                    ModelActionExecutionPolicies.CertificationCampaignEntityType,
                    campaignId,
                    cancellationToken);
            return ToActionResult(response);
        }
        catch (Exception error) when (error is JsonException or System.ComponentModel.DataAnnotations.ValidationException)
        { return BadRequest(new { error = error.Message }); }
    }

    private ObjectResult ToActionResult(
        UseCaseResponse response
    )
    {
        return StatusCode((int)response.Status, response.Value);
    }

}
