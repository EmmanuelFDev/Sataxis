using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface IAuditLogApplicationService
{
    Task<AuditChangePresentation?> ReadChangesAsync(long id, CancellationToken cancellationToken = default);

    IReadOnlyDictionary<long, AuditChangeSummary> ReadChangeSummaries(IReadOnlyList<AuditLog> logs);

    Task<IReadOnlySet<long>> ReadPersonCreationReservationIdsAsync(
        IReadOnlyList<AuditLog> logs, CancellationToken cancellationToken = default);

    Task<PagedResult<AuditLog>> SearchAsync(
        AuditLogSearchRequest request,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<AuditLog>> ExportAsync(
        bool includeTechnical,
        int limit = 5000,
        CancellationToken cancellationToken = default,
        AuditLogSearchRequest? request = null
    );

    Task<IReadOnlyDictionary<long, AuditReasonPresentation>> ReadReasonPresentationsAsync(
        IReadOnlyList<AuditLog> logs,
        CancellationToken cancellationToken = default);

}
