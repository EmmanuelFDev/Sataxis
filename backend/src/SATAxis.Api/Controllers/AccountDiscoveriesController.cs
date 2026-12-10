using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/accountdiscoveries")]
[ResourcePermission(AccountPermissions.Read)]
[ResourcePermission(ConnectorPermissions.Read)]
[ResourcePermission(PersonPermissions.Read)]
public sealed class AccountDiscoveriesController(IAccountDiscoveryReviewService review) : ControllerBase
{
    [HttpPost("connectors/{connectorId}/preview/{personId}")]
    [ResourcePermission(AccountPermissions.PreviewDiscovery)]
    [ResourcePermission(ConnectorPermissions.PreviewData)]
    public async Task<IActionResult> Preview(Guid connectorId, Guid personId,
        [FromServices] IExecutionQueueService queue, [FromServices] IAccountPolicyService policies,
        [FromServices] ITechnicalCatalogLifecycleService lifecycle,
        [FromServices] ICrudService<Connector> connectors, CancellationToken ct)
    {
        try
        {
            if (await lifecycle.ValidateConnectorMutationAsync(connectorId, ct) is { } blocked)
                return StatusCode((int)blocked.Status, blocked.Value);
            var connector = await connectors.GetByPublicIdAsync(connectorId, ct);
            if (connector is null) return NotFound();
            var policy = await policies.ReadAsync(connectorId, ct);
            var item = await queue.EnqueueAsync(new EnqueueExecutionRequest(
                JobType: ExecutionQueueTypes.ConnectorRead, QueueName: ExecutionQueueNames.Imports,
                PayloadJson: JsonSerializer.Serialize(new { connectorId, personId,
                    operationVariant = AccountDiscoveryPreviewQueue.OperationVariant, policyRevision = policy.Revision }),
                RequestSource: "SATAxis.Api", EntityType: nameof(Connector),
                InternalEntityId: connector.Id, MaxAttempts: 1), ct);
            return Accepted(new { executionQueueItemId = item.PublicId, status = item.Status });
        }
        catch (AccountNamePolicyException error) { return BadRequest(new { message = error.Message }); }
    }

    [HttpGet("previews/{jobId}")]
    [ResourcePermission(AccountPermissions.PreviewDiscovery)]
    [ResourcePermission(ConnectorPermissions.PreviewData)]
    public async Task<IActionResult> PreviewResult(Guid jobId, [FromServices] IExecutionQueueService queue, CancellationToken ct)
    {
        var item = await queue.GetAsync(jobId, ct);
        if (item is null || item.JobType != ExecutionQueueTypes.ConnectorRead || !AccountDiscoveryPreviewQueue.Matches(item.PayloadJson)) return NotFound();
        var result = item.Status == ExecutionQueueStatuses.Completed
            ? JsonSerializer.Deserialize<AccountDiscoveryExternalPreview>(item.ResultJson, new JsonSerializerOptions(JsonSerializerDefaults.Web)) : null;
        return Ok(new { id = item.PublicId, status = item.Status, result,
            error = item.Status == ExecutionQueueStatuses.Failed ? "No se pudo completar la prueba. Revise el detalle de la tarea." : null });
    }

    [HttpGet("runs/{runId}")]
    [ResourcePermission(AccountPermissions.ReadDiscovery)]
    public async Task<ActionResult<IReadOnlyList<AccountDiscoveryExecutionView>>> Run(Guid runId, CancellationToken ct)
        => Ok(await review.ReadRunAsync(runId, ct));

    [HttpGet("runs/{runId}/table")]
    [ResourcePermission(AccountPermissions.ReadDiscovery)]
    public async Task<ActionResult<AccountDiscoveryRunTablePage>> RunTable(Guid runId,[FromQuery]AccountDiscoveryRunTableQuery query,CancellationToken ct)
    {
        try{return Ok(await review.ReadRunTableAsync(runId,query,ct));}
        catch(AccountNamePolicyException error){return BadRequest(new{message=error.Message});}
    }

    [HttpGet("{executionId}/coverage")]
    [ResourcePermission(AccountPermissions.ReadDiscovery)]
    public async Task<ActionResult<AccountDiscoveryCoveragePage>> Coverage(Guid executionId,CancellationToken ct,
        [FromQuery]int page=1,[FromQuery]int pageSize=25,[FromQuery]string sortBy="",[FromQuery]string sortDir="asc")
    {
        try{return Ok(await review.ReadCoveragePageAsync(executionId,page,pageSize,sortBy,sortDir,ct));}
        catch(AccountNamePolicyException error){return BadRequest(new{message=error.Message});}
    }

    [HttpGet("{executionId}/observations")]
    [ResourcePermission(AccountPermissions.ReadDiscovery)]
    public async Task<ActionResult<AccountDiscoveryObservationPage>> Observations(Guid executionId, CancellationToken ct,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 25)
    {
        try { return Ok(await review.ReadObservationsAsync(executionId, page, pageSize, ct)); }
        catch (AccountNamePolicyException error) { return BadRequest(new { message = error.Message }); }
    }

    [HttpPost("observations/{observationId}/resolutions")]
    [ResourcePermission(AccountPermissions.ReadDiscovery)]
    [ResourcePermission(AccountPermissions.ResolveDiscoveryOwnership)]
    [ResourcePermission(AccountPermissions.UpdateOwnership)]
    public async Task<ActionResult<AccountOwnershipResolutionView>> Resolve(Guid observationId, ResolveAccountOwnershipRequest request, CancellationToken ct)
    {
        try { return Ok(await review.ResolveAsync(observationId, request, ct)); }
        catch (AccountNamePolicyException error) { return BadRequest(new { message = error.Message }); }
    }
}
