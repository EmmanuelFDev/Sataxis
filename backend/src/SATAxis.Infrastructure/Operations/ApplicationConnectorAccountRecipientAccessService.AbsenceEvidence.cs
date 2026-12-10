using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private async Task<Dictionary<(long? RoleId, long? PermissionId), long>> ReadCurrentRecipientAbsenceEvidenceAsync(
        ApplicationConnectorAccountRecipient link, Account account, AccountTechnicalConnection relation,
        BusinessApplicationConnector target, ResolvedReconciliationScope scope, CancellationToken ct)
    {
        if (scope.RoleIds.Length + scope.PermissionIds.Length == 0) return [];
        var roleStates = await _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Include(x => x.TechnicalRole!).ThenInclude(x => x.TechnicalAccessResource)
            .Where(x => !x.IsDeleted && x.AccountId == account.Id && scope.RoleIds.Contains(x.TechnicalRoleId))
            .ToArrayAsync(ct);
        var permissionStates = await _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
            .Include(x => x.TechnicalPermission!).ThenInclude(x => x.TechnicalAccessResource)
            .Where(x => !x.IsDeleted && x.AccountId == account.Id && scope.PermissionIds.Contains(x.TechnicalPermissionId))
            .ToArrayAsync(ct);
        var evidence = await _db.PlatformAccessChangeEvidence.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.AccountId == account.Id && x.PersonId == link.PersonId
                && x.ConnectorId == target.ConnectorId
                && (x.TechnicalRoleId.HasValue && scope.RoleIds.Contains(x.TechnicalRoleId.Value)
                    || x.TechnicalPermissionId.HasValue && scope.PermissionIds.Contains(x.TechnicalPermissionId.Value)))
            .GroupBy(x => new { x.TechnicalRoleId, x.TechnicalPermissionId })
            .Select(group => group.OrderByDescending(x => x.StartedAt).ThenByDescending(x => x.Id).First())
            .ToArrayAsync(ct);
        var evidenceByTarget = evidence.ToDictionary(x => (x.TechnicalRoleId, x.TechnicalPermissionId));
        var evidenceTaskIds = evidence.Select(x => x.AccessRemediationTaskId).OfType<long>().Distinct().ToArray();
        var verifiedTasks = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && evidenceTaskIds.Contains(x.Id)
                && x.Status == AccessRemediationStatuses.Verified && !x.IsDryRunOnly
                && x.AccountId == account.Id && x.PersonId == link.PersonId
                && x.ConnectorId == target.ConnectorId && x.BusinessApplicationId == target.BusinessApplicationId
                && x.AccountTechnicalConnectionId == relation.Id)
            .ToDictionaryAsync(x => x.Id, ct);
        var connector = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == target.ConnectorId, ct);
        var result = new Dictionary<(long? RoleId, long? PermissionId), long>();
        void AddIfVerified(long? roleId, long? permissionId, string state, DateTimeOffset? observedAt, TechnicalAccessResource? resource)
        {
            evidenceByTarget.TryGetValue((roleId, permissionId), out var proof);
            if (state != TechnicalAccessAssignmentStates.Absent || observedAt is not { } observed
                || resource is null || resource.TechnicalConnectionId != relation.TechnicalConnectionId
                || proof?.AccessRemediationTaskId is not { } taskId || !verifiedTasks.TryGetValue(taskId, out var task)
                || !task.VerifiedAt.HasValue || task.VerifiedAt < observed
                || connector.UpdatedAt > proof.StartedAt || connector.CreatedAt > proof.StartedAt
                || connector.TechnicalConnection.UpdatedAt > proof.StartedAt
                || connector.TechnicalConnection.CreatedAt > proof.StartedAt
                || !ConfirmsRecipientAccessAbsence(proof, relation, resource, observed)) return;
            result[(roleId, permissionId)] = proof.Id;
        }
        foreach (var state in roleStates)
            AddIfVerified(state.TechnicalRoleId, null, state.ObservedState, state.LastObservedAt, state.TechnicalRole?.TechnicalAccessResource);
        foreach (var state in permissionStates)
            AddIfVerified(null, state.TechnicalPermissionId, state.ObservedState, state.LastObservedAt, state.TechnicalPermission?.TechnicalAccessResource);
        return result;
    }
}
