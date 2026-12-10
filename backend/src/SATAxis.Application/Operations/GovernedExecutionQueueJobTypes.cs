using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public static class GovernedExecutionQueueJobTypes
{
    public static IReadOnlyList<string> All { get; } = Array.AsReadOnly(
    [
        ExecutionQueueTypes.PositionModelApplication,
        ExecutionQueueTypes.RoleModelApplication,
        ExecutionQueueTypes.LaborRoleModelApplication,
        ExecutionQueueTypes.PermissionModelApplication,
        ExecutionQueueTypes.AgileRoleModelApplication,
        ExecutionQueueTypes.AgileStructureModelApplication,
        ExecutionQueueTypes.PersonAgileRoleAssignmentApplication,
        ExecutionQueueTypes.PersonAgileRoleAssignmentRemoval,
        ExecutionQueueTypes.AgilePersonLifecycle,
        ExecutionQueueTypes.OrganizationUnitPositionLifecycle,
        ExecutionQueueTypes.FormalOrganizationLifecycle,
        ExecutionQueueTypes.TechnicalCatalogLifecycle,
        ExecutionQueueTypes.OperationalCatalogLifecycle,
        ExecutionQueueTypes.AccessModelReconciliation
    ]);

    public static bool Contains(string? jobType)
        => !string.IsNullOrWhiteSpace(jobType)
           && All.Contains(jobType, StringComparer.OrdinalIgnoreCase);
}
