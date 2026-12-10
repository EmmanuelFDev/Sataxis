
using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExcelDataReader;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using TechnicalAccessRuntimeCommand = SATAxis.Infrastructure.Services.AccessImpactService.TechnicalAccessRuntimeCommand;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ConnectorService : IConnectorService
{
    private readonly SataxisDbContext _db;
    private readonly IConnectorCaptureService _capture;

    public ConnectorService(
        SataxisDbContext db,
        IConnectorCaptureService capture
    )
    {
        _db = db;
        _capture = capture;
    }

    public Task<ConnectorTestResultDto> TestAsync(
        Guid connectorId,
        CancellationToken cancellationToken = default
    )
    {
        return _capture.TestAsync(connectorId, cancellationToken);
    }

    public Task<ConnectorPreviewResultDto> PreviewAsync(
        Guid connectorId,
        int limit = 20,
        CancellationToken cancellationToken = default
    )
    {
        return _capture.PreviewAsync(connectorId, limit, cancellationToken);
    }

    public Task<ConnectorRunSummaryDto?> RunAsync(
        Guid connectorId,
        RunConnectorRequest request,
        CancellationToken cancellationToken = default
    )
    {
        return _capture.CaptureAsync(connectorId, request, cancellationToken);
    }

    public async Task<IReadOnlyList<ConnectorRun>> GetRunsAsync(
        Guid connectorId,
        CancellationToken cancellationToken = default
    )
    {
        var id = await PublicEntityIdResolver.ResolveIdAsync<Connector>(_db, connectorId, cancellationToken);
        return id.HasValue
            ? await _db.ConnectorRuns.AsNoTracking().Include(x => x.SyncWarnings).Where(x => x.ConnectorId == id.Value).OrderByDescending(x => x.StartedAt).ToListAsync(cancellationToken)
            : Array.Empty<ConnectorRun>();
    }

    public Task<ConnectorRun?> GetRunAsync(
        Guid runId,
        CancellationToken cancellationToken = default
    )
    {
        return _db.ConnectorRuns.AsNoTracking().Include(x => x.SyncWarnings).FirstOrDefaultAsync(x => x.PublicId == runId, cancellationToken);
    }

    public async Task<PagedResult<ConnectorRunLog>> GetLogsAsync(
        Guid runId,
        ConnectorRunLogQuery query,
        CancellationToken cancellationToken = default
    )
    {
        var id = await PublicEntityIdResolver.ResolveIdAsync<ConnectorRun>(_db, runId, cancellationToken);
        return await ConnectorRunLogPageQuery.ReadAsync(_db.ConnectorRunLogs.AsNoTracking(), id, query, cancellationToken);
    }

    public async Task<IReadOnlyList<ConnectorRunWarningPublicResponse>> GetPublicWarningsAsync(
        Guid runId,
        CancellationToken cancellationToken = default
    )
    {
        var id = await PublicEntityIdResolver.ResolveIdAsync<ConnectorRun>(_db, runId, cancellationToken);
        if (!id.HasValue)
        {
            return Array.Empty<ConnectorRunWarningPublicResponse>();
        }

        return await _db.ConnectorSyncWarnings.AsNoTracking()
            .Where(warning => warning.ConnectorRunId == id.Value)
            .OrderBy(warning => warning.Id)
            .Select(warning => new ConnectorRunWarningPublicResponse(
                runId,
                warning.Code,
                warning.Message))
            .ToListAsync(cancellationToken);
    }

    public async Task<ConnectorRawSnapshot?> GetSnapshotAsync(
        Guid runId,
        CancellationToken cancellationToken = default
    )
    {
        var id = await PublicEntityIdResolver.ResolveIdAsync<ConnectorRun>(_db, runId, cancellationToken);
        return id.HasValue
            ? await _db.ConnectorRawSnapshots.AsNoTracking().FirstOrDefaultAsync(x => x.ConnectorRunId == id.Value, cancellationToken)
            : null;
    }
}
