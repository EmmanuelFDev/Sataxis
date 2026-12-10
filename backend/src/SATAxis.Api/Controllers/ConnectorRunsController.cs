using SATAxis.Api.Security;
using SATAxis.Application.Auth;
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
[Route("api/connectorruns")]
[ResourcePermission(ConnectorPermissions.Read)]
[ResourcePermission(ConnectorPermissions.ReadExecutionDetails)]
public sealed class ConnectorRunsController : DynamicEntityQueryController<ConnectorRun, ConnectorRunDynamicQueryDto>
{
    private readonly IConnectorService _service;
    public ConnectorRunsController(
        IConnectorService service,
        ICrudService<ConnectorRun> crudService,
        IDynamicEntityQueryService<ConnectorRun> dynamicQueries
    )
        : base(crudService, dynamicQueries)
    {
        _service = service;
    }
    [HttpGet("{runId}")]
    public async Task<IActionResult> Get(
        Guid runId,
        CancellationToken ct
    )
    {
        return (await _service.GetRunAsync(runId, ct)) is { } run
               ? Ok(ToResponse(run))
               : NotFound();
    }
    [HttpGet("{runId}/diagnostic")]
    public async Task<IActionResult> Diagnostic(Guid runId, CancellationToken ct)
        => Ok(new ConnectorRunDiagnosticResponse(await _service.GetDiagnosticAsync(runId, ct)));

    [HttpGet("{runId}/logs")]
    public async Task<IActionResult> Logs(
        Guid runId,
        [FromQuery] ConnectorRunLogQuery query,
        CancellationToken ct
    )
    {
        var page = await _service.GetLogsAsync(runId, query, ct);
        return Ok(new PagedResult<ConnectorRunLogPublicResponse>(page.Items.Select(log => new ConnectorRunLogPublicResponse(
               runId,
               log.Timestamp,
               log.Level,
               log.Message,
               log.DetailsJson)).ToArray(), page.Total, page.Page, page.PageSize));
    }
    [HttpGet("{runId}/warnings")]
    public async Task<IActionResult> Warnings(
        Guid runId,
        CancellationToken ct
    )
    {
        return Ok(await _service.GetPublicWarningsAsync(runId, ct));
    }
    [HttpGet("{runId}/snapshot")]
    [ResourcePermission(ConnectorPermissions.ReadRawSnapshots)]
    public async Task<IActionResult> Snapshot(
        Guid runId,
        CancellationToken ct
    )
    {
        return (await _service.GetSnapshotAsync(runId, ct)) is { } snapshot
               ? Ok(new ConnectorRawSnapshotPublicResponse(
                   runId,
                   snapshot.SourceType,
                   snapshot.ContentJson,
                   snapshot.Hash,
                   snapshot.RecordCount))
               : NotFound();
    }

    private static ConnectorRunPublicResponse ToResponse(
        ConnectorRun run
    )
    {
        return new(
               run.PublicId,
               null,
               run.RunNumber,
               run.Status,
               run.TriggeredBy,
               run.DryRun,
               run.StartedAt,
               run.FinishedAt,
               run.RecordsRead,
               run.RecordsNormalized,
               run.ErrorCount,
               run.WarningCount,
               run.Summary,
               run.SyncWarnings?.OrderBy(warning => warning.Id).Select(warning =>
                   new ConnectorRunWarningPublicResponse(run.PublicId, warning.Code, warning.Message)).ToArray());
    }
}
