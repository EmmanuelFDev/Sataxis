namespace SATAxis.Application.Operations;

/// <summary>Conserva atómica la revisión de accesos y publica su despacho después del commit.</summary>
public interface IAccessPolicyPendingTaskCoordinator
{
    Task RequireNoReservedTasksAsync(Guid policyId, CancellationToken ct);
    Task<IReadOnlyList<Guid>> RefreshAsync(Guid policyId, bool forceReauthorization, CancellationToken ct);
    Task DispatchAsync(IReadOnlyList<Guid> taskIds, CancellationToken ct);
}
