using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using SATAxis.Api.Services;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/executionqueue")]
[ResourcePermission(WorkerPermissions.Read)]
public sealed class ExecutionQueueController
    : DynamicEntityQueryController<ExecutionQueueItem, ExecutionQueueItemDynamicQueryDto>
{
    private readonly IExecutionQueueService _queue;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly GovernedOperationsRealtimeNotifier? _governedOperationsRealtime;

    public ExecutionQueueController(
        ICrudService<ExecutionQueueItem> crud,
        IDynamicEntityQueryService<ExecutionQueueItem> dynamicQueries,
        IExecutionQueueService queue,
        IOptions<JsonOptions>? jsonOptions = null,
        GovernedOperationsRealtimeNotifier? governedOperationsRealtime = null
    )
        : base(crud, dynamicQueries)
    {
        _queue = queue;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new(JsonSerializerDefaults.Web);
        _governedOperationsRealtime = governedOperationsRealtime;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<ExecutionQueueItemDto>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null,
        [FromQuery] string? queueName = null,
        [FromQuery] string? jobType = null,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        CancellationToken cancellationToken = default,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null
    )
    {
        return Ok(await _queue.ListAsync(
            new PagedRequest(page, pageSize, search, sortBy, sortDir),
            status: status,
            queueName: queueName,
            jobType: jobType,
            cancellationToken: cancellationToken,
            from: from,
            to: to));
    }

    [HttpGet("metrics")]
    [ResourcePermission(WorkerPermissions.ReadMetrics)]
    public async Task<ActionResult<ExecutionQueueMetricsDto>> Metrics(
        [FromServices] IResourcePermissionEvaluator permissions,
        CancellationToken cancellationToken
    )
    {
        var grants = await permissions.ReadCurrentAsync(cancellationToken);
        var metrics = await _queue.MetricsAsync(cancellationToken);
        return Ok(metrics.ForConsole(grants.Contains(WorkerPermissions.ReadSettings, StringComparer.Ordinal),
            grants.Contains(WorkerPermissions.ReadLogs, StringComparer.Ordinal)));
    }

    [HttpGet("logs")]
    [ResourcePermission(WorkerPermissions.ReadLogs)]
    public async Task<ActionResult<PagedResult<ExecutionQueueItemLogDto>>> Logs(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 100,
        [FromQuery] string? search = null,
        [FromQuery] Guid? executionQueueItemId = null,
        [FromQuery] string? level = null,
        [FromQuery] string? status = null,
        [FromQuery] string? queueName = null,
        [FromQuery] DateTimeOffset? from = null,
        [FromQuery] DateTimeOffset? to = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        return Ok(await _queue.LogsByPublicIdAsync(new PagedRequest(page, pageSize, search, sortBy, sortDir), executionQueueItemId, level, status, queueName, from, to, cancellationToken));
    }

    [HttpGet("settings")]
    [ResourcePermission(WorkerPermissions.ReadSettings)]
    public async Task<ActionResult<WorkerRuntimeSettingsDto>> Settings(
        CancellationToken cancellationToken
    )
    {
        return Ok(await _queue.GetSettingsAsync(cancellationToken));
    }

    [HttpPut("settings")]
    [ResourcePermission(WorkerPermissions.UpdateSettings)]
    public async Task<ActionResult<WorkerRuntimeSettingsDto>> SaveSettings(
        [FromBody] PutWorkerSettingsRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            Validator.ValidateObject(request, new ValidationContext(request), true);
            return Ok(await _queue.UpdateSettingsAsync(request, cancellationToken));
        }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
        catch (ResourceVersionConflictException error) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, error)); }
    }

    [HttpPost("settings/update")]
    [ResourcePermission(WorkerPermissions.UpdateSettings)]
    public Task<ActionResult<WorkerRuntimeSettingsDto>> SaveSettingsViaPost(
        [FromBody] PutWorkerSettingsRequest request,
        CancellationToken cancellationToken
    )
    {
        return SaveSettings(request, cancellationToken);
    }

    [HttpPatch("settings")]
    [ResourcePermission(WorkerPermissions.UpdateSettings)]
    public async Task<ActionResult<WorkerRuntimeSettingsDto>> PatchSettings([FromBody] PatchRequest<PutWorkerSettingsRequest> request, CancellationToken cancellationToken)
    {
        var current = await _queue.GetSettingsAsync(cancellationToken);
        if (!current.RowVersion.SequenceEqual(request.RowVersion))
            return Conflict(new { error = "La configuración del Worker cambió. Recargue y revise la edición." });
        PutWorkerSettingsRequest replacement;
        try { replacement = PartialUpdateContract<PutWorkerSettingsRequest>.Apply(PutWorkerSettingsRequest.From(current), request, _jsonOptions); }
        catch (Exception error) when (error is JsonException or ValidationException)
        { return BadRequest(new { error = "La configuración propuesta para el Worker no es válida." }); }
        return await SaveSettings(replacement, cancellationToken);
    }

    [HttpPost("control/pause")]
    [ResourcePermission(WorkerPermissions.ControlQueue)]
    public async Task<ActionResult<WorkerRuntimeSettingsDto>> PauseGlobal(
        [FromBody] SimpleCommentRequest? request,
        CancellationToken cancellationToken
    )
    {
        return Ok(await _queue.PauseGlobalAsync(request?.Comment ?? string.Empty, cancellationToken));
    }

    [HttpPost("control/resume")]
    [ResourcePermission(WorkerPermissions.ControlQueue)]
    public async Task<ActionResult<WorkerRuntimeSettingsDto>> ResumeGlobal(
        [FromBody] SimpleCommentRequest? request,
        CancellationToken cancellationToken
    )
    {
        return Ok(await _queue.ResumeGlobalAsync(request?.Comment ?? string.Empty, cancellationToken));
    }

    [HttpPost("control/reload")]
    [ResourcePermission(WorkerPermissions.ControlQueue)]
    public async Task<ActionResult<WorkerRuntimeSettingsDto>> Reload(
        [FromBody] SimpleCommentRequest? request,
        CancellationToken cancellationToken
    )
    {
        return Ok(await _queue.ReloadConfigurationAsync(request?.Comment ?? string.Empty, cancellationToken));
    }

    [HttpGet("control/commands")]
    [ResourcePermission(WorkerPermissions.ReadSettings)]
    public async Task<ActionResult<PagedResult<WorkerControlCommandDto>>> ControlCommands(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null,
        [FromQuery] string? commandType = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        return Ok(await _queue.ControlCommandsAsync(new PagedRequest(page, pageSize, search, sortBy, sortDir), status, commandType, cancellationToken));
    }

    [HttpPost("control/commands")]
    [ResourcePermission(WorkerPermissions.ControlQueue, WorkerPermissions.RestartService)]
    public async Task<ActionResult<WorkerControlCommandDto>> RequestControlCommand(
        [FromBody] RequestWorkerControlCommandRequest request,
        [FromServices] IResourcePermissionEvaluator permissions,
        CancellationToken cancellationToken
    )
    {
        var commandType = request.CommandType?.Trim();
        var serviceControl = string.Equals(commandType, WorkerControlCommandTypes.RestartService, StringComparison.OrdinalIgnoreCase)
            || string.Equals(commandType, WorkerControlCommandTypes.StopService, StringComparison.OrdinalIgnoreCase);
        await permissions.RequireAsync([serviceControl ? WorkerPermissions.RestartService : WorkerPermissions.ControlQueue], cancellationToken);
        var command = await _queue.RequestControlCommandAsync(request, cancellationToken);
        return Ok(command);
    }

    [HttpPost("control/restartservice")]
    [ResourcePermission(WorkerPermissions.RestartService)]
    public async Task<ActionResult<WorkerControlCommandDto>> RestartService(
        [FromBody] SimpleCommentRequest? request,
        CancellationToken cancellationToken
    )
    {
        var command = await _queue.RequestControlCommandAsync(new RequestWorkerControlCommandRequest(WorkerControlCommandTypes.RestartService, request?.Comment ?? string.Empty), cancellationToken);
        return Ok(command);
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<ExecutionQueueItemDto>> Get(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var item = await _queue.GetAsync(id, cancellationToken);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpGet("{id}/trace")]
    public async Task<ActionResult<ExecutionQueueTracePage>> Trace(
        Guid id,
        [FromServices] IExecutionQueueTraceService trace,
        [FromQuery] string section = "tasks",
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null,
        CancellationToken cancellationToken = default,
        [FromQuery] bool directChildrenOnly = false
    )
    {
        var result = await trace.GetAsync(id, section, page, pageSize, cancellationToken, sortBy, sortDir, search, status, directChildrenOnly);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpGet("{id}/failures")]
    public async Task<ActionResult<ExecutionQueueFailurePage>> Failures(
        Guid id,
        [FromServices] IExecutionQueueTraceService trace,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] bool includeHistorical = false,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        var result = await trace.GetFailuresAsync(
            id, page, pageSize, includeHistorical, search, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("diagnostics/{queueName}/smoketest")]
    [ResourcePermission(WorkerPermissions.RunDiagnostics)]
    public async Task<ActionResult<ExecutionQueueItemDto>> SmokeTest(
        string queueName,
        CancellationToken cancellationToken
    )
    {
        var normalizedQueue = ExecutionQueueNames.Normalize(queueName);
        if (!ExecutionQueueNames.IsKnown(normalizedQueue))
        {
            return BadRequest(new
            {
                message = $"La cola '{queueName}' no forma parte del catálogo SATAxis.",
                queues = ExecutionQueueNames.All
            });
        }

        try
        {
            var item = await _queue.EnqueueSmokeTestAsync(normalizedQueue, cancellationToken);
            return AcceptedAtAction(nameof(Get), new { id = item.PublicId }, item);
        }
        catch (ExecutionQueueDisabledException ex)
        {
            return Conflict(new { message = ex.Message, queueName = ex.QueueName });
        }
    }

    [HttpPost("{id}/progress")]
    [ResourcePermission(WorkerPermissions.ReportProgress)]
    public async Task<ActionResult<ExecutionQueueItemDto>> Progress(
        Guid id,
        [FromBody] UpdateExecutionQueueProgressRequest request,
        CancellationToken cancellationToken
    )
    {
        var item = await _queue.UpdateProgressAsync(id, request, cancellationToken);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpPost("{id}/observe")]
    [ResourcePermission(WorkerPermissions.Observe)]
    public async Task<ActionResult<ExecutionQueueItemDto>> Observe(
        Guid id, [FromBody] SATAxis.Application.Operations.ObserveAccessRemediationRequest request,
        [FromServices] SATAxis.Application.Operations.IAccessRemediationObservationService observation,
        CancellationToken cancellationToken)
    {
        var result = await observation.QueueForExecutionAsync(id, request.Comment, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("apply")]
    [ResourcePermission(WorkerPermissions.Observe, WorkerPermissions.Retry, WorkerPermissions.Pause, WorkerPermissions.Resume, WorkerPermissions.Cancel)]
    public async Task<ActionResult<ExecutionQueueBulkActionResultDto>> Apply(
        [FromBody] ExecutionQueueBulkActionRequest request,
        [FromServices] IResourcePermissionEvaluator permissions,
        [FromServices] SATAxis.Application.Operations.IAccessRemediationObservationService observation,
        CancellationToken cancellationToken)
    {
        var action = request.Action?.Trim().ToLowerInvariant();
        var permission = action switch
        {
            "pause" => WorkerPermissions.Pause,
            "resume" => WorkerPermissions.Resume,
            "retry" => WorkerPermissions.Retry,
            "cancel" => WorkerPermissions.Cancel,
            "observe" => WorkerPermissions.Observe,
            _ => null
        };
        if (permission is null) return BadRequest(new { error = "La acción solicitada no es válida para la cola del Worker." });
        await permissions.RequireAsync([permission], cancellationToken);
        var result = action == "observe"
            ? await observation.QueueForExecutionsAsync(request.Ids, request.Comment ?? string.Empty, cancellationToken)
            : await _queue.ExecuteBulkActionAsync(request, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{id}/retryplan")]
    public async Task<ActionResult<SATAxis.Application.Operations.ExecutionQueueRetryPlanDto>> RetryPlan(Guid id,
        CancellationToken cancellationToken)
    {
        var result = await _queue.GetDescendantRetryPlanAsync(id, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("{id}/retrydescendants")]
    [ResourcePermission(WorkerPermissions.Retry)]
    public async Task<ActionResult<SATAxis.Application.Operations.ExecutionQueueRetryResultDto>> RetryDescendants(Guid id,
        [FromBody] SATAxis.Application.Operations.RetryExecutionQueueDescendantsRequest request, CancellationToken cancellationToken)
    {
        var result = await _queue.RetryDescendantsAsync(id, request, cancellationToken);
        if (result?.Accepted > 0)
        {
            var root = await _queue.GetAsync(id, cancellationToken);
            await PublishOperationalStateAsync(root, cancellationToken);
        }
        return result is null ? NotFound() : Ok(result);
    }

    private async Task PublishOperationalStateAsync(ExecutionQueueItemDto? item, CancellationToken cancellationToken)
    {
        if (item is null || _governedOperationsRealtime is null
            || !GovernedRealtimeEntityTypes.TryNormalize(item.EntityType, out var entityType))
            return;
        await _governedOperationsRealtime.PublishAsync(
            GovernedOperationRealtimeChangeDto.OperationalState(item.PublicIdentifier, entityType),
            cancellationToken);
    }

    [HttpPost("{id}/resolveoutcome")]
    [ResourcePermission(WorkerPermissions.ResolveOutcome)]
    public async Task<ActionResult<ExecutionQueueItemDto>> ResolveOutcome(Guid id,
        [FromBody] SATAxis.Application.Operations.ResolveExternalOutcomeRequest request,
        [FromServices] SATAxis.Application.Operations.IAccessRemediationObservationService observation,
        CancellationToken cancellationToken)
    {
        var result = await observation.QueueExternalOutcomeRecoveryAsync(id, request, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("{id}/closeadministrative")]
    [ResourcePermission(WorkerPermissions.CloseAdministrative)]
    public async Task<ActionResult<ExecutionQueueItemDto>> CloseAdministrative(Guid id,
        [FromBody] CloseAdministrativeRequest request, CancellationToken cancellationToken)
    {
        var result = await _queue.CloseAdministrativeAsync(id, request, cancellationToken);
        if (result is not null) await PublishOperationalStateAsync(result, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("{id}/recoveroperability")]
    [ResourcePermission(WorkerPermissions.RecoverOperability)]
    public async Task<ActionResult<ExecutionQueueItemDto>> RecoverOperability(Guid id,
        [FromBody] SATAxis.Application.Operations.RecoverOperabilityRequest request, CancellationToken cancellationToken)
    {
        var result = await _queue.RecoverOperabilityAsync(id, request, cancellationToken);
        if (result is not null) await PublishOperationalStateAsync(result, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    [HttpPost("{id}/retry")]
    [ResourcePermission(WorkerPermissions.Retry)]
    public async Task<ActionResult<ExecutionQueueItemDto>> Retry(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
        var item = await _queue.RetryAsync(id, reason, cancellationToken);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpPost("{id}/pause")]
    [ResourcePermission(WorkerPermissions.Pause)]
    public async Task<ActionResult<ExecutionQueueItemDto>> Pause(
        Guid id,
        [FromBody] SimpleCommentRequest? request,
        CancellationToken cancellationToken
    )
    {
        var item = await _queue.PauseAsync(id, request?.Comment ?? string.Empty, cancellationToken);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpPost("{id}/resume")]
    [ResourcePermission(WorkerPermissions.Resume)]
    public async Task<ActionResult<ExecutionQueueItemDto>> Resume(
        Guid id,
        [FromBody] SimpleCommentRequest? request,
        CancellationToken cancellationToken
    )
    {
        var item = await _queue.ResumeAsync(id, request?.Comment ?? string.Empty, cancellationToken);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpPost("{id}/cancel")]
    [ResourcePermission(WorkerPermissions.Cancel)]
    public async Task<ActionResult<ExecutionQueueItemDto>> Cancel(
        Guid id,
        [FromBody] SimpleCommentRequest? request,
        CancellationToken cancellationToken
    )
    {
        var item = await _queue.CancelAsync(id, request?.Comment ?? string.Empty, cancellationToken);
        return item is null ? NotFound() : Ok(item);
    }

    public sealed record SimpleCommentRequest(
        string? Comment
    );
}
