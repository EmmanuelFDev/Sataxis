using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Abstractions;

public interface IAccessImpactService
{
    Task BeginTemporalReconciliationNoticeByInternalIdAsync(long internalTaskId, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    Task ApplyAdditionalLaborRoleDefinitionByInternalTaskIdAsync(long internalTaskId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("El servicio no admite aplicar altas gobernadas de Rol Laboral adicional.");

    Task<IReadOnlyList<LogicalAccountRequirementPreviewDto>?> PreviewLaborRoleAccountsAsync(
        Guid personId, Guid laborRoleId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException("El servicio no admite consultar Cuentas para Roles Laborales adicionales.");

    Task<AccessImpactResultDto?> AssignLaborRoleAsync(
        Guid personId,
        Guid laborRoleId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessImpactResultDto?> AssignLaborRoleByInternalIdAsync(
        long internalPersonId,
        long internalLaborRoleId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessImpactResultDto?> RemoveLaborRoleAssignmentAsync(
        Guid personId,
        Guid assignmentId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessImpactResultDto?> RemoveLaborRoleAssignmentByInternalIdAsync(
        long internalPersonId,
        long internalAssignmentId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessImpactResultDto?> ApplyPositionModelAsync(
        Guid personId,
        Guid? positionId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessImpactResultDto?> ApplyPositionModelByInternalIdAsync(
        long internalPersonId,
        long? internalPositionId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessImpactResultDto?> ReconcilePersonAccessByInternalIdAsync(
        long internalPersonId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default
    );

    Task ApplyLaborRoleModelChangeByInternalIdAsync(
        long internalLaborRoleId,
        string afterJson,
        long? internalExecutionQueueItemId,
        CancellationToken cancellationToken = default
    );
    Task PrepareAgileActivationCheckpointByInternalIdAsync(
        string entityType,
        long internalEntityId,
        string afterJson,
        long internalExecutionQueueItemId,
        CancellationToken cancellationToken = default
    ) => throw new InvalidOperationException(
        "No está disponible la preparación del alcance Agile de activación.");

    Task<IReadOnlyList<long>> ApplyAgileStructureRoleConfigurationChangeByInternalIdAsync(
        long internalAgileStructureRoleConfigurationId,
        string afterJson,
        long? internalExecutionQueueItemId,
        CancellationToken cancellationToken = default
    );
    Task ApplyAgileRoleChangeByInternalIdAsync(
        long internalAgileRoleId,
        string afterJson,
        long? internalExecutionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task ApplyAgileStructureChangeByInternalIdAsync(
        string structureType,
        long internalStructureId,
        string afterJson,
        long? internalExecutionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task ApplyPersonAgileLifecycleByInternalIdAsync(
        long internalPersonId,
        string action,
        long? internalExecutionQueueItemId,
        CancellationToken cancellationToken = default
    );

    Task<AccessImpactResultDto?> ApplyPersonAgileRoleAssignmentByInternalIdAsync(
        long internalAssignmentId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessImpactResultDto?> RemovePersonAgileRoleAssignmentByInternalIdAsync(
        long internalAssignmentId,
        AccessImpactRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AutomatedRemediationResultDto?> ExecuteAccessRemediationTaskByInternalIdAsync(
        long internalAccessRemediationTaskId,
        AutomatedRemediationRequest request,
        CancellationToken cancellationToken = default
    );

}
