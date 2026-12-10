namespace SATAxis.Application.Operations;

public interface IPersonWorkspaceQueryService
{
    Task<UseCaseResponse> GetOrganizationalAssignmentHistoryAsync(Guid personId, Guid assignmentId,
        GovernedOperationHistoryQuery query, CancellationToken cancellationToken = default);

    Task<UseCaseResponse> GetOrganizationalMovementHistoryAsync(Guid personId, Guid movementId,
        GovernedOperationHistoryQuery query, CancellationToken cancellationToken = default);

    Task<object> GetPageMetricsAsync(
        IReadOnlyCollection<Guid> personIds,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> GetAccountsAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> GetOrganizationalAssignmentDetailsAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> GetLaborRoleDetailsAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> GetFormalAssignmentsAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    );

    Task<long?> ResolveInternalPersonIdAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> GetAccessSummaryAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> GetSummaryAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    );

}
