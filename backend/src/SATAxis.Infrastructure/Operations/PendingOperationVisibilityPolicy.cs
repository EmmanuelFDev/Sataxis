using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Visibilidad de relaciones; no modifica la autoridad ni los bloqueos de la tarea.</summary>
internal static class PendingOperationVisibilityPolicy
{
    internal static bool IncludesSubject(string context, RelatedOperationSubject subject)
    {
        if (context == subject.EntityType && subject.OwnerId == subject.EntityId) return true;
        return context switch
        {
            nameof(Person) => subject.EntityType is nameof(Account) or nameof(AccountTechnicalConnection)
                or nameof(PersonOrganizationalAssignment) or nameof(PersonOrganizationalMovement)
                or nameof(PersonAdditionalLaborRoleAssignment) or nameof(PersonAgileRoleAssignment),
            nameof(OrganizationUnit) => subject.EntityType is nameof(OrganizationUnitPosition) or nameof(OrganizationUnitPositionLaborRole),
            nameof(Position) => subject.EntityType is nameof(PositionLaborRole) or nameof(OrganizationUnitPosition)
                or nameof(OrganizationUnitPositionLaborRole) or nameof(OrganizationUnit),
            nameof(OrganizationUnitType) or nameof(CostCenter) or nameof(Connector)
                or nameof(TechnicalConnection) or nameof(TechnicalPlatform) => false,
            nameof(Account) => subject.EntityType == nameof(AccountTechnicalConnection),
            nameof(AgileRole) => subject.EntityType == nameof(AgileStructureRoleConfiguration),
            nameof(BusinessApplication) => subject.EntityType is nameof(TechnicalRole) or nameof(TechnicalPermission)
                or nameof(BusinessApplicationConnector) or nameof(BusinessApplicationBusinessProcess),
            nameof(TechnicalRole) => subject.EntityType is nameof(TechnicalRoleOperation) or nameof(BusinessApplication),
            nameof(TechnicalPermission) => subject.EntityType is nameof(TechnicalPermissionOperation) or nameof(BusinessApplication),
            nameof(PersonOrganizationalAssignment) => subject.EntityType is nameof(PersonOrganizationalMovement) or nameof(Person),
            nameof(OrganizationUnitPosition) => subject.EntityType is nameof(OrganizationUnitPositionLaborRole) or nameof(OrganizationUnit),
            _ => true
        };
    }

    internal static bool IncludesRoot(string context, long ownerId, ExecutionQueueItem root,
        IReadOnlyList<ModelChangeApprovalRequirement> requirements)
    {
        if (root.EntityType == context && root.EntityId == ownerId) return true;
        if (context is nameof(SysUser) or nameof(SysGroup))
            return PendingOperationContextPolicy.CanManageRelated(context, ownerId, root, requirements);
        if (context == nameof(AgileTribe) && root.EntityType == nameof(AgileSquad))
            return root.OperationType != ExecutionOperationTypes.Delete
                && requirements.All(scope => scope.OperationType != ExecutionOperationTypes.Delete);
        return true;
    }

    internal static bool IncludesIndependentAccess(string context) => context is nameof(Person) or nameof(Account)
        or nameof(CertificationCampaign) or nameof(CertificationCampaignRun) or nameof(AccessDeviation) or nameof(AccessPolicyException);
}
