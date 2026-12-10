using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Serialization;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Operations;
using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;
using SATAxis.Api.Services;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[Route("api/scheduledjobs")]
[ResourcePermission(ScheduledJobPermissions.Read)]
public sealed class ScheduledJobsController : DynamicPublicDtoCrudController<ScheduledJob, ScheduledJobResponse, ScheduledJob, ScheduledJobDynamicQueryDto>
{
    private IManualBusinessActionService ManualActions => _manualActions ?? throw new InvalidOperationException("No está disponible el gobierno de operaciones manuales.");
    private readonly IManualBusinessActionService? _manualActions;
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly IScheduledJobService _service;
    private readonly IExecutionQueueService _executionQueue;
    private readonly GovernedOperationsRealtimeNotifier? _realtime;

    public ScheduledJobsController(
        ICrudService<ScheduledJob> crud,
        IDynamicEntityQueryService<ScheduledJob> dynamicQueries,
        IScheduledJobService service,
        IExecutionQueueService executionQueue,
        IOptions<JsonOptions>? jsonOptions = null,
        GovernedOperationsRealtimeNotifier? realtime = null,
        IManualBusinessActionService? manualActions = null
    )
        : base(crud, dynamicQueries)
    {
        _manualActions = manualActions;
        _service = service;
        _executionQueue = executionQueue;
        _jsonOptions = jsonOptions?.Value.JsonSerializerOptions ?? new(JsonSerializerDefaults.Web);
        _realtime = realtime;
    }

    protected override Task<OperationResult<ScheduledJob>> ResolveAsync(ScheduledJob request, CancellationToken cancellationToken)
        => Task.FromResult(OperationResult<ScheduledJob>.Success(request));
    protected override Task<ScheduledJobResponse> ToResponseAsync(ScheduledJob entity, CancellationToken cancellationToken)
        => _service.ToResponseAsync(entity, cancellationToken);
    protected override Task<IReadOnlyList<ScheduledJobResponse>> ToResponsesAsync(IReadOnlyCollection<ScheduledJob> entities, CancellationToken cancellationToken)
        => _service.ToResponsesAsync(entities, cancellationToken);

    [HttpGet]
    public override async Task<ActionResult<PagedResult<ScheduledJobResponse>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        [FromQuery] string? search = null,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null,
        CancellationToken cancellationToken = default
    )
    {
        var filters = Request.Query
            .Where(x => x.Key.StartsWith("filter.", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(
                x => x.Key["filter.".Length..],
                x => x.Value.ToString(),
                StringComparer.OrdinalIgnoreCase);
        var result = await Crud.ListAsync(
            new PagedRequest(page, pageSize, search, sortBy, sortDir, filters),
            cancellationToken);
        var items = await _service.ToResponsesAsync(result.Items, cancellationToken);
        return Ok(new PagedResult<ScheduledJobResponse>(items, result.Total, result.Page, result.PageSize));
    }

    [HttpGet("{id}")]
    public override async Task<ActionResult<ScheduledJobResponse>> Get(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        var entity = await Crud.GetByPublicIdAsync(id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }
        return Ok(await _service.ToResponseAsync(entity, cancellationToken));
    }

    [NonAction]
    public override Task<ActionResult<ScheduledJobResponse>> Create(ScheduledJob request, CancellationToken cancellationToken)
        => throw new NotSupportedException("El alta requiere el contrato específico del proceso.");

    [HttpPost]
    [ResourcePermission(ScheduledJobPermissions.Create)]
    public async Task<ActionResult<ScheduledJobResponse>> Create([FromBody] CreateScheduledJobRequest request, [FromServices] IResourcePermissionEvaluator permissions, CancellationToken cancellationToken)
    {
        try
        {
            Validator.ValidateObject(request, new ValidationContext(request), true);
            if (request.IsEnabled) await permissions.RequireAsync([ScheduledJobPermissions.Activate], cancellationToken);
            var response = await _service.CreateConfigurationAsync(request.ToEntity(), cancellationToken, request.OperationReason);
            return StatusCode((int)response.Status, response.Value);
        }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [NonAction]
    public override Task<ActionResult<ScheduledJobResponse>> Update(Guid id, ScheduledJob entity, CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición requiere el contrato PUT específico del proceso.");

    [NonAction]
    public override Task<ActionResult<ScheduledJobResponse>> UpdateViaPost(Guid id, ScheduledJob entity, CancellationToken cancellationToken)
        => throw new NotSupportedException("La edición requiere el contrato PUT específico del proceso.");

    [HttpPut("{id}")]
    [ResourcePermission(ScheduledJobPermissions.UpdateAttributes)]
    public async Task<ActionResult<ScheduledJobResponse>> Replace(Guid id, [FromBody] PutScheduledJobRequest request, CancellationToken cancellationToken)
    {
        try { Validator.ValidateObject(request, new ValidationContext(request), true); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
        try
        {
            var result = await _service.UpdateConfigurationAsync(id, request, cancellationToken);
            return StatusCode((int)result.Status, result.Value);
        }
        catch (ResourceVersionConflictException error) { return Conflict(await SATAxis.Api.Diagnostics.GovernedConflict.ResponseAsync(HttpContext, error)); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("{id}/update")]
    [ResourcePermission(ScheduledJobPermissions.UpdateAttributes)]
    public Task<ActionResult<ScheduledJobResponse>> ReplaceViaPost(Guid id, [FromBody] PutScheduledJobRequest request, CancellationToken cancellationToken)
        => Replace(id, request, cancellationToken);

    [HttpPatch("{id}")]
    [ResourcePermission(ScheduledJobPermissions.UpdateAttributes)]
    public async Task<ActionResult<ScheduledJobResponse>> Patch(Guid id, [FromBody] PatchRequest<PutScheduledJobRequest> request, CancellationToken cancellationToken)
    {
        var current = await Crud.GetByPublicIdAsync(id, cancellationToken);
        if (current is null) return NotFound();
        if (!current.RowVersion.SequenceEqual(request.RowVersion))
            return Conflict(new { error = "El proceso cambió. Recargue y revise la edición." });
        PutScheduledJobRequest replacement;
        try { replacement = PartialUpdateContract<PutScheduledJobRequest>.Apply(PutScheduledJobRequest.From(current), request, _jsonOptions); }
        catch (Exception error) when (error is JsonException or ValidationException)
        { return BadRequest(new { error = "Los cambios del proceso no son válidos." }); }
        return await Replace(id, replacement, cancellationToken);
    }

    [HttpDelete("{id}")]
    [ResourcePermission(ScheduledJobPermissions.Delete)]
    public override async Task<IActionResult> Delete(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, cancellationToken);
            var response = await _service.DeleteAsync(id, cancellationToken, reason);
            if ((int)response.Status < StatusCodes.Status400BadRequest && _realtime is not null)
                await _realtime.PublishListCompositionAsync(ModelActionExecutionPolicies.ScheduledJobEntityType, id, cancellationToken);
            return ToActionResult(response);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [ResourcePermission(ScheduledJobPermissions.Delete)]
    public override async Task<IActionResult> DeleteViaPost(
        Guid id,
        CancellationToken cancellationToken
    )
    {
        return await Delete(id, cancellationToken);
    }

    [HttpPost("{id}/enable")]
    [ResourcePermission(ScheduledJobPermissions.Activate)]
    public async Task<IActionResult> Enable(
        Guid id,
        CancellationToken ct
    )
    {
        if (await _service.ValidateMutationAsync(id, ct) is { } blocked)
        {
            return ToActionResult(blocked);
        }
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, ct);
            return ToActionResult(await _service.EnableAsync(id, ct, reason));
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("{id}/disable")]
    [ResourcePermission(ScheduledJobPermissions.Deactivate)]
    public async Task<IActionResult> Disable(
        Guid id,
        CancellationToken ct
    )
    {
        if (await _service.ValidateMutationAsync(id, ct) is { } blocked)
        {
            return ToActionResult(blocked);
        }
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, ct);
            return ToActionResult(await _service.DisableAsync(id, ct, reason));
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("{id}/runnow")]
    [ResourcePermission(ScheduledJobPermissions.RunManually)]
    public async Task<IActionResult> RunNow(
        Guid id,
        CancellationToken ct
    )
    {
        if (await _service.ValidateMutationAsync(id, ct) is { } blocked)
        {
            return ToActionResult(blocked);
        }
        var settings = await _executionQueue.GetSettingsAsync(ct);
        if (settings.Paused)
        {
            return Conflict(new { paused = true, message = "Cola pausada: termina lo que ya está corriendo y no se inician nuevas ejecuciones hasta reactivar." });
        }
        try
        {
            var reason = await OperationReasonCommandReader.ReadAsync(ControllerContext.HttpContext?.Request, ct);
            var result = await ManualActions.RequestJobExecutionAsync(id, ct, reason);
            if (_realtime is not null)
                await _realtime.PublishRowChangedAsync(ModelActionExecutionPolicies.ScheduledJobEntityType, id, ct);
            return result is null ? NotFound() : Ok(result);
        }
        catch (JsonException) { return BadRequest(new { error = "El cuerpo de la operación no es JSON válido." }); }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpPost("queue/pause")]
    [ResourcePermission(ScheduledJobPermissions.ControlQueue)]
    public async Task<IActionResult> PauseQueue(
        CancellationToken ct
    )
    {
        var settings = await _executionQueue.PauseGlobalAsync("Pausa solicitada desde Centro de procesos y colas.", ct);
        return Ok(new { paused = settings.Paused, message = "Cola pausada. Las ejecuciones en curso terminan de forma controlada y no se toman nuevas tareas hasta reactivar." });
    }

    [HttpPost("queue/resume")]
    [ResourcePermission(ScheduledJobPermissions.ControlQueue)]
    public async Task<IActionResult> ResumeQueue(
        CancellationToken ct
    )
    {
        var settings = await _executionQueue.ResumeGlobalAsync("Reactivación solicitada desde Centro de procesos y colas.", ct);
        return Ok(new { paused = settings.Paused, message = "Cola reactivada. El Worker puede volver a tomar ejecuciones pendientes." });
    }

    [HttpGet("queue")]
    public async Task<IActionResult> Queue(
        [FromQuery] ScheduledQueueQueryRequest query,
        CancellationToken ct
    )
    {
        var settings = await _executionQueue.GetSettingsAsync(ct);
        try
        {
            var result = await _service.GetQueueOverviewAsync(settings.Paused, query, ct);
            return Ok(new { total = result.Total, items = result.Items, page = result.Page, pageSize = result.PageSize, paused = result.Paused, message = result.Message });
        }
        catch (ValidationException error) { return BadRequest(new { error = error.Message }); }
    }

    [HttpGet("queue/state")]
    public async Task<IActionResult> QueueState(CancellationToken ct)
    {
        var settings = await _executionQueue.GetSettingsAsync(ct);
        return Ok(new { paused = settings.Paused });
    }

    [HttpGet("{id}/runs")]
    public async Task<IActionResult> Runs(
        Guid id,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default,
        [FromQuery] int page = 1,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortDir = null
    )
    {
        var result = await _service.GetRunsAsync(id, pageSize, ct, page, sortBy, sortDir);
        return result is null ? NotFound() : Ok(new { total = result.Total, page = result.Page, pageSize = result.PageSize, items = result.Items, job = new { id = result.JobId, result.Name, result.Module, result.Status } });
    }

    private ObjectResult ToActionResult(
        UseCaseResponse response
    )
    {
        return StatusCode((int)response.Status, response.Value);
    }
}
