using System.Data;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Infrastructure.Querying;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed class SapHrRunQueryService : ISapHrRunQueryService
{
    private readonly IApplicationDataSession _data;
    public SapHrRunQueryService(
        IApplicationDataSession data
    )
    {
        _data = data;
    }
    public async Task<IReadOnlyList<ConnectorRunPublicResponse>> GetRecentRunsAsync(
        int limit = 20,
        CancellationToken cancellationToken = default
    )
    {
        return await _data.Query<ConnectorRun>()
            .Where(x => x.TriggeredBy == "SAP_HR_BULK_LOAD")
            .OrderByDescending(x => x.StartedAt)
            .Take(Math.Clamp(limit, 1, 500))
            .Select(run => new ConnectorRunPublicResponse(
                run.PublicId,
                _data.Query<Connector>().Where(connector => connector.Id == run.ConnectorId).Select(connector => (Guid?)connector.PublicId).FirstOrDefault(),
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
                _data.Query<ConnectorSyncWarning>()
                    .Where(warning => warning.ConnectorRunId == run.Id)
                    .OrderBy(warning => warning.Id)
                    .Select(warning => new ConnectorRunWarningPublicResponse(
                        run.PublicId,
                        warning.Code,
                        warning.Message))
                    .ToArray()))
            .ToListAsync(cancellationToken);
    }
}
