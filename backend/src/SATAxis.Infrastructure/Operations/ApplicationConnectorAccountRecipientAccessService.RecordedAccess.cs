using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private async Task<ResolvedReconciliationScope?> ResolveRecordedRecipientAccessAsync(
        ApplicationConnectorAccountRecipient link, Account account, long applicationId, long connectorId,
        CancellationToken ct)
    {
        // El catálogo define destinos posibles, no accesos de esta Cuenta. Una
        // consulta de cierre anterior tampoco convierte todo el catálogo en suyo.
        var roles = (await _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.AccountId == account.Id && x.TechnicalRole!.BusinessApplicationId == applicationId
                && x.TechnicalRole.ConnectorId == connectorId
                && x.TechnicalRole.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement
                && (x.ObservedState != TechnicalAccessAssignmentStates.Absent || x.AssignedAt.HasValue))
            .Select(x => x.TechnicalRoleId).ToArrayAsync(ct)).ToHashSet();
        var permissions = (await _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.AccountId == account.Id && x.TechnicalPermission!.BusinessApplicationId == applicationId
                && x.TechnicalPermission.ConnectorId == connectorId
                && (x.ObservedState != TechnicalAccessAssignmentStates.Absent || x.GrantedAt.HasValue))
            .Select(x => x.TechnicalPermissionId).ToArrayAsync(ct)).ToHashSet();
        var tasks = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && !x.IsDryRunOnly && x.AccountId == account.Id && x.PersonId == link.PersonId
                && x.BusinessApplicationId == applicationId && x.ConnectorId == connectorId
                && (x.AccountTechnicalConnectionId == null || x.AccountTechnicalConnectionId == link.AccountTechnicalConnectionId)
                && x.RemediationType != AccessRemediationTypes.RecipientClosureVerification
                && (x.TechnicalRoleId != null || x.TechnicalPermissionId != null))
            .ToArrayAsync(ct);
        var unresolved = tasks.Where(task => task.Status is AccessRemediationStatuses.Cancelled
                or AccessRemediationStatuses.Rejected or AccessRemediationStatuses.Closed or AccessRemediationStatuses.Failed)
            .Where(task => !tasks.Any(x => x.Id > task.Id && x.TechnicalRoleId == task.TechnicalRoleId
                && x.TechnicalPermissionId == task.TechnicalPermissionId
                && x.Status == AccessRemediationStatuses.Verified && x.VerifiedAt.HasValue)).ToArray();
        if (unresolved.Any(x => x.Status == AccessRemediationStatuses.Failed)
            || await CancelledRetirementRevocationsHavePossibleEffectsAsync(unresolved, ct)) return null;
        // Una concesión que nunca llegó a la plataforma no crea un destino a
        // revocar. Los estados observados conservan su autoridad independiente.
        var unappliedGrants = unresolved.Where(x => x.RemediationType.EndsWith("Grant", StringComparison.Ordinal))
            .Select(x => x.Id).ToHashSet();
        foreach (var task in tasks.Where(x => !unappliedGrants.Contains(x.Id)))
        {
            if (task.TechnicalRoleId is { } roleId) roles.Add(roleId);
            if (task.TechnicalPermissionId is { } permissionId) permissions.Add(permissionId);
        }
        return new(roles.Order().ToArray(), permissions.Order().ToArray());
    }
}
