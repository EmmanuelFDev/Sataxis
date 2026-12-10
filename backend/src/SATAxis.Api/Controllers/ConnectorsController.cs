using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Serialization;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/connectors")]
[ResourcePermission(ConnectorPermissions.Read)]
public sealed class ConnectorsController : DynamicEntityQueryController<Connector, ConnectorDynamicQueryDto>
{
    private readonly IConnectorService _service;
    private readonly IExecutionQueueService _queue;
    private readonly IConnectorOperationConfigurationService _operationConfigurations;
    private readonly ITechnicalCatalogLifecycleService _lifecycle;

    public ConnectorsController(
        IConnectorService service,
        IExecutionQueueService queue,
        IConnectorOperationConfigurationService operationConfigurations,
        ITechnicalCatalogLifecycleService lifecycle,
        ICrudService<Connector> crudService,
        IDynamicEntityQueryService<Connector> dynamicQueries
    )
        : base(crudService, dynamicQueries)
    {
        _service = service;
        _queue = queue;
        _operationConfigurations = operationConfigurations;
        _lifecycle = lifecycle;
    }

    [HttpGet("{id}/operationconfigurations")]
    public async Task<IActionResult> GetOperationConfigurations(
        Guid id,
        CancellationToken ct = default
    )
    {
        return Ok(await _operationConfigurations.GetAsync(id, ct));
    }

    [HttpGet("{id}/technicalcapabilities")]
    public async Task<IActionResult> GetTechnicalCapabilities(
        Guid id,
        CancellationToken ct
    )
    {
        return Ok(await _operationConfigurations.GetCapabilitiesAsync(id, ct));
    }

    [HttpPut("{id}/operationconfigurations")]
    [ResourcePermission(ConnectorPermissions.ConfigureOperations)]
    public async Task<IActionResult> SaveOperationConfigurations(
        Guid id,
        [FromBody] PutConnectorOperationsRequest request,
        CancellationToken ct
    )
    {
        if (await _lifecycle.ValidateConnectorMutationAsync(id, ct) is { } blocked)
        {
            return StatusCode((int)blocked.Status, blocked.Value);
        }
        var result = await _operationConfigurations.ReplaceAsync(id, request, ct);
        return StatusCode((int)result.Status, result.Value);
    }

    [HttpPost("{id}/test")]
    [ResourcePermission(ConnectorPermissions.TestConnection)]
    public async Task<IActionResult> Test(
        Guid id,
        CancellationToken ct
    )
    {
        if (await _lifecycle.ValidateConnectorMutationAsync(id, ct) is { } blocked)
        {
            return StatusCode((int)blocked.Status, blocked.Value);
        }
        return Ok(await _service.TestAsync(id, ct));
    }

    [HttpGet("{id}/preview")]
    [ResourcePermission(ConnectorPermissions.PreviewData)]
    public async Task<IActionResult> Preview(
        Guid id,
        [FromQuery] int limit = 20,
        CancellationToken ct = default
    )
    {
        if (await _lifecycle.ValidateConnectorMutationAsync(id, ct) is { } blocked)
        {
            return StatusCode((int)blocked.Status, blocked.Value);
        }
        return Ok(await _service.PreviewAsync(id, limit, ct));
    }

    [HttpPost("{id}/run")]
    [ResourcePermission(ConnectorPermissions.ExecuteRead)]
    public async Task<IActionResult> Run(
        Guid id,
        [FromBody] RunConnectorRequest request,
        CancellationToken ct
    )
    {
        if (await _lifecycle.ValidateConnectorMutationAsync(id, ct) is { } blocked)
        {
            return StatusCode((int)blocked.Status, blocked.Value);
        }
        var connector = await Crud.GetByPublicIdAsync(id, ct);
        if (connector is null) return NotFound();
        var test = await _service.TestAsync(id, ct);
        if (!test.Success)
        {
            return BadRequest(new { message = test.Message, details = test.Details });
        }
        var item = await _queue.EnqueueAsync(new EnqueueExecutionRequest(
            JobType: ExecutionQueueTypes.ConnectorRead,
            QueueName: ExecutionQueueNames.Imports,
            PayloadJson: JsonSerializer.Serialize(new { connectorId = id, request.DryRun, request.TriggeredBy }),
            Priority: "High",
            PriorityWeight: 25,
            RequestSource: "SATAxis.Api",
            EntityType: nameof(Connector),
            InternalEntityId: connector.Id,
            MaxAttempts: 3), ct);
        return Accepted(new { queued = true, executionQueueItemId = item.PublicId, connectorId = id, status = item.Status });
    }
}
