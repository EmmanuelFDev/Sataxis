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

public sealed class ConnectorManagementQueryService : IConnectorManagementQueryService
{
    private readonly IApplicationDataSession _data;
    public ConnectorManagementQueryService(
        IApplicationDataSession data
    )
    {
        _data = data;
    }

    public async Task<OperationResult<IReadOnlyList<Connector>>> GetConnectorsBySystemAsync(
        Guid technicalPlatformId,
        CancellationToken cancellationToken = default
    )
    {
        var technicalPlatform = await _data.Query<TechnicalPlatform>().FirstOrDefaultAsync(x => x.PublicId == technicalPlatformId, cancellationToken);
        if (technicalPlatform is null)
        {
            return OperationResult<IReadOnlyList<Connector>>.NotFound();
        }
        var rows = await _data.Query<Connector>().Where(x => x.TechnicalConnection.TechnicalPlatformId == technicalPlatform.Id).OrderBy(x => x.Name).ToListAsync(cancellationToken);
        return OperationResult<IReadOnlyList<Connector>>.Success(rows);
    }

    public async Task<OperationResult<IReadOnlyList<ConnectorRun>>> GetRunsByConnectorAsync(
        Guid connectorId,
        int limit = 50,
        CancellationToken cancellationToken = default
    )
    {
        var connector = await _data.Query<Connector>().FirstOrDefaultAsync(x => x.PublicId == connectorId, cancellationToken);
        if (connector is null)
        {
            return OperationResult<IReadOnlyList<ConnectorRun>>.NotFound();
        }
        var rows = await _data.Query<ConnectorRun>().Where(x => x.ConnectorId == connector.Id).OrderByDescending(x => x.StartedAt).Take(Math.Clamp(limit, 1, 500)).ToListAsync(cancellationToken);
        return OperationResult<IReadOnlyList<ConnectorRun>>.Success(rows);
    }

    public async Task<OperationResult<PagedResult<ConnectorRunLog>>> GetRunLogsAsync(
        Guid runId,
        ConnectorRunLogQuery query,
        CancellationToken cancellationToken = default
    )
    {
        var run = await _data.Query<ConnectorRun>().FirstOrDefaultAsync(x => x.PublicId == runId, cancellationToken);
        if (run is null)
        {
            return OperationResult<PagedResult<ConnectorRunLog>>.NotFound();
        }
        var rows = await ConnectorRunLogPageQuery.ReadAsync(_data.Query<ConnectorRunLog>(), run.Id, query, cancellationToken);
        return OperationResult<PagedResult<ConnectorRunLog>>.Success(rows);
    }
}
