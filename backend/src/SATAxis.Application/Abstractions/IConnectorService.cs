using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface IConnectorService
{
    Task<ConnectorRunDiagnosticView?> GetDiagnosticAsync(Guid runId, CancellationToken cancellationToken = default);

    Task<ConnectorTestResultDto> TestAsync(
        Guid connectorId,
        CancellationToken cancellationToken = default
    );

    Task<ConnectorPreviewResultDto> PreviewAsync(
        Guid connectorId,
        int limit = 20,
        CancellationToken cancellationToken = default
    );

    Task<ConnectorRunSummaryDto?> RunAsync(
        Guid connectorId,
        RunConnectorRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<ConnectorRun>> GetRunsAsync(
        Guid connectorId,
        CancellationToken cancellationToken = default
    );

    Task<ConnectorRun?> GetRunAsync(
        Guid runId,
        CancellationToken cancellationToken = default
    );

    Task<PagedResult<ConnectorRunLog>> GetLogsAsync(
        Guid runId,
        ConnectorRunLogQuery query,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<ConnectorRunWarningPublicResponse>> GetPublicWarningsAsync(
        Guid runId,
        CancellationToken cancellationToken = default
    );

    Task<ConnectorRawSnapshot?> GetSnapshotAsync(
        Guid runId,
        CancellationToken cancellationToken = default
    );

}
