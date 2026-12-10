using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface IConnectorManagementQueryService
{
    Task<OperationResult<IReadOnlyList<Connector>>> GetConnectorsBySystemAsync(
        Guid technicalPlatformId,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<IReadOnlyList<ConnectorRun>>> GetRunsByConnectorAsync(
        Guid connectorId,
        int limit = 50,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<PagedResult<ConnectorRunLog>>> GetRunLogsAsync(
        Guid runId,
        ConnectorRunLogQuery query,
        CancellationToken cancellationToken = default
    );
}
