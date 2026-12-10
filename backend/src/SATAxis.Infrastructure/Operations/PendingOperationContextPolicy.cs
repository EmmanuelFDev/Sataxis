using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Acota la gestión al contexto habitual de la operación, sin cambiar su autoridad.</summary>
internal static class PendingOperationContextPolicy
{
    private static readonly HashSet<(string Context, string Entity, string Operation)> AgileBusinessScopes = ModelBusinessActionCatalog.All
        .Where(action => action.EntityType is nameof(AgileTribe) or nameof(AgileSquad) or nameof(AgileChapter) or nameof(AgileGuild))
        .Select(action => (action.EntityType, action.PolicyEntityType, action.PolicyOperationType)).ToHashSet();

    internal static bool CanManageRelated(string ownerType, long ownerId, ExecutionQueueItem root,
        IReadOnlyList<ModelChangeApprovalRequirement> requirements)
    {
        if (root.EntityType == ownerType) return root.EntityId == ownerId;
        // Una propuesta conjunta se gestiona completa o sólo se consulta desde este contexto.
        return requirements.Count > 0
            ? requirements.All(scope => CanManageSubject(ownerType, scope.EntityType ?? root.EntityType, scope.OperationType))
            : CanManageSubject(ownerType, root.EntityType, root.OperationType);
    }

    internal static bool CanManageAccess(string ownerType) => ownerType is nameof(Person) or nameof(Account)
        or nameof(CertificationCampaign) or nameof(CertificationCampaignRun)
        or nameof(AccessDeviation) or nameof(AccessPolicyException);

    private static bool CanManageSubject(string ownerType, string subjectType, string operationType)
    {
        if (ownerType == subjectType) return true;
        if (AgileBusinessScopes.Contains((ownerType, subjectType, operationType))) return true;
        if (ownerType == nameof(AgileStructureRoleConfiguration) && subjectType == nameof(Person)
            && (AgileBusinessScopes.Contains((nameof(AgileTribe), subjectType, operationType))
                || AgileBusinessScopes.Contains((nameof(AgileSquad), subjectType, operationType))
                || AgileBusinessScopes.Contains((nameof(AgileChapter), subjectType, operationType))
                || AgileBusinessScopes.Contains((nameof(AgileGuild), subjectType, operationType)))) return true;
        if (ownerType is nameof(SysUser) or nameof(SysGroup) or nameof(SysRole)
            && subjectType is nameof(SysUser) or nameof(SysGroup) or nameof(SysRole))
            return operationType is ExecutionOperationTypes.UpdateSystemRoles or ExecutionOperationTypes.UpdateSystemGroups
                or ExecutionOperationTypes.UpdateSystemAssignments;
        return ownerType switch
    {
        nameof(Person) => subjectType is nameof(Account) or nameof(AccountTechnicalConnection)
            or nameof(PersonOrganizationalAssignment) or nameof(PersonOrganizationalMovement)
            or nameof(PersonAdditionalLaborRoleAssignment) or nameof(PersonAgileRoleAssignment),
        nameof(OrganizationUnit) => subjectType is nameof(OrganizationUnitPosition) or nameof(OrganizationUnitPositionLaborRole),
        nameof(Position) => subjectType is nameof(PositionLaborRole) or nameof(OrganizationUnitPosition)
            or nameof(OrganizationUnitPositionLaborRole),
        nameof(LaborRole) => subjectType is nameof(LaborRoleTechnicalRoleRequirement) or nameof(LaborRoleTechnicalPermissionRequirement),
        nameof(AgileTribe) => subjectType is nameof(AgileStructureRoleConfiguration) or nameof(PersonAgileRoleAssignment)
            or nameof(AgileTribeBusinessProcess),
        nameof(AgileSquad) or nameof(AgileChapter) or nameof(AgileGuild) => subjectType is nameof(AgileStructureRoleConfiguration)
            or nameof(PersonAgileRoleAssignment),
        nameof(AgileRole) => subjectType == nameof(AgileStructureRoleConfiguration),
        nameof(AgileStructureRoleConfiguration) => subjectType == nameof(PersonAgileRoleAssignment),
        nameof(Account) => subjectType == nameof(AccountTechnicalConnection),
        nameof(BusinessApplication) => subjectType is nameof(BusinessApplicationConnector) or nameof(BusinessApplicationBusinessProcess)
            or nameof(TechnicalRole) or nameof(TechnicalPermission),
        nameof(TechnicalRole) => subjectType == nameof(TechnicalRoleOperation),
        nameof(TechnicalPermission) => subjectType == nameof(TechnicalPermissionOperation),
        nameof(CertificationCampaign) => subjectType is nameof(CertificationCampaignRun) or nameof(CertificationItem),
        nameof(CertificationCampaignRun) => subjectType == nameof(CertificationItem),
        nameof(AccessDeviation) => subjectType == nameof(AccessPolicyException),
        nameof(AccessPolicyException) => subjectType.StartsWith("AccessPolicyExceptionExpiration:", StringComparison.Ordinal),
        nameof(ScheduledJob) => subjectType is nameof(ScheduledJobRun) or nameof(ReportRun),
        nameof(ReportDefinition) => subjectType == nameof(ReportRun),
        _ => false
        };
    }
}
