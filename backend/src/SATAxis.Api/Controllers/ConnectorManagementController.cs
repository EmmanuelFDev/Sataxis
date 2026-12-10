using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Controllers;

[ApiController]
[Route("api/connectormanagement")]
[ResourcePermission(ConnectorPermissions.Read)]
public sealed class ConnectorManagementController : ControllerBase
{
    private readonly IConnectorManagementQueryService _queries;
    public ConnectorManagementController(
        IConnectorManagementQueryService queries
    )
    {
        _queries = queries;
    }

    [HttpGet("technicalplatforms/{technicalPlatformId}/connectors")]
    public async Task<IActionResult> ByTechnicalPlatform(
        Guid technicalPlatformId,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(
               await _queries.GetConnectorsBySystemAsync(technicalPlatformId, cancellationToken),
               connectors => connectors.Select(connector => new ConnectorPublicResponse(
                   connector.PublicId,
                   technicalPlatformId,
                   connector.Code,
                   connector.Name,
                   connector.TechnicalConnection.Type,
                   connector.Status,
                   connector.ReadOnlyMode,
                   connector.SupportsRemediation,
                   connector.Description)).ToArray());
    }

    [HttpGet("connectors/{connectorId}/runs")]
    [ResourcePermission(ConnectorPermissions.ReadExecutionDetails)]
    public async Task<IActionResult> Runs(
        Guid connectorId,
        CancellationToken cancellationToken
    )
    {
        return ToActionResult(
               await _queries.GetRunsByConnectorAsync(connectorId, cancellationToken: cancellationToken),
               runs => runs.Select(run => ToResponse(run, connectorId)).ToArray());
    }

    [HttpGet("runs/{runId}/logs")]
    [ResourcePermission(ConnectorPermissions.ReadExecutionDetails)]
    public async Task<IActionResult> Logs(
        Guid runId,
        [FromQuery] ConnectorRunLogQuery query,
        CancellationToken cancellationToken
    )
    {
        var result = await _queries.GetRunLogsAsync(runId, query, cancellationToken);
        if (result.Status == OperationStatus.NotFound) return NotFound();
        if (result.Status == OperationStatus.ValidationError) return BadRequest(new { message = result.Error });
        if (result.Status != OperationStatus.Success || result.Value is null)
            return StatusCode(StatusCodes.Status500InternalServerError);
        var page = result.Value;
        return Ok(new PagedResult<ConnectorRunLogPublicResponse>(page.Items.Select(log => new ConnectorRunLogPublicResponse(
                   runId,
                   log.Timestamp,
                   log.Level,
                   log.Message,
                   log.DetailsJson)).ToArray(), page.Total, page.Page, page.PageSize));
    }

    private IActionResult ToActionResult<TSource, TResponse>(
        OperationResult<IReadOnlyList<TSource>> result,
        Func<IReadOnlyList<TSource>, IReadOnlyList<TResponse>> map
    )
    {
        return result.Status switch
        {
            OperationStatus.Success => Ok(map(result.Value ?? Array.Empty<TSource>())),
            OperationStatus.NotFound => NotFound(),
            OperationStatus.ValidationError => BadRequest(new { message = result.Error }),
            _ => StatusCode(StatusCodes.Status500InternalServerError)
        };
    }

    private static ConnectorRunPublicResponse ToResponse(
        ConnectorRun run,
        Guid? connectorId
    )
    {
        return new(
               run.PublicId,
               connectorId,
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
