using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Batch;

public sealed partial class AccessImpactPopulationQuery
{
    // Una raíz lógica usa sus propios orígenes. Sus padres se comparan como raíces distintas.
    internal async Task<IReadOnlyList<long>> GetForTechnicalRootAsync(long id, bool isRole, CancellationToken ct)
    {
        IReadOnlyList<long>? configured = isRole
            ? (await GetTechnicalRolePopulationAsync(id, includeAncestors: false, ct))?.PersonIds
            : (await GetTechnicalPermissionPopulationAsync(id, includeRelatedRoles: false, ct))?.PersonIds;
        var people = (configured ?? []).ToHashSet();
        var now = DateTimeOffset.UtcNow;
        var exceptions = _db.AccessPolicyExceptions.AsNoTracking()
            .Where(exception => !exception.IsDeleted && exception.ApprovedBySysUserId.HasValue
                && exception.ExpiresAt >= now && (exception.Status == "" || exception.Status == "Active"
                    || exception.Status == "Activo" || exception.Status == "Approved"));
        var fromItems = from exception in exceptions
                        join item in _db.CertificationItems.AsNoTracking() on exception.CertificationItemId equals (long?)item.Id
                        where !item.IsDeleted && (isRole ? item.TechnicalRoleId == id : item.TechnicalPermissionId == id)
                        select item.PersonId;
        var fromDeviations = from exception in exceptions
                             join deviation in _db.AccessDeviations.AsNoTracking() on exception.AccessDeviationId equals (long?)deviation.Id
                             where !deviation.IsDeleted && (isRole ? deviation.TechnicalRoleId == id : deviation.TechnicalPermissionId == id)
                             select deviation.PersonId;
        people.UnionWith(await fromItems.Union(fromDeviations).Where(personId => personId > 0)
            .Select(personId => personId!.Value).ToArrayAsync(ct));
        return people.Where(personId => personId > 0).Order().ToArray();
    }

    internal async Task<IReadOnlyList<long>> GetForRecordedTechnicalTargetsAsync(long rootId, bool isRole,
        PolicyAccessReconciliationScope scope, bool removal, CancellationToken ct)
    {
        var roleIds = (removal ? scope.RemovedTechnicalRoleIds : scope.GrantTechnicalRoleIds) ?? [];
        var permissionIds = (removal ? scope.RemovedTechnicalPermissionIds : scope.GrantTechnicalPermissionIds) ?? [];
        if (roleIds.Count + permissionIds.Count == 0) return [];

        var roles = _db.AccountTechnicalRoleAssignments.AsNoTracking()
            .Where(assignment => !assignment.IsDeleted && roleIds.Contains(assignment.TechnicalRoleId)
                && (isRole && assignment.TechnicalRoleId == rootId || removal && isRole
                    && assignment.Sources!.Any(source => !source.IsDeleted && source.RequestedTechnicalRoleId == rootId))
                && (assignment.DesiredState == TechnicalAccessAssignmentStates.Present
                    || removal && assignment.ObservedState == TechnicalAccessAssignmentStates.Present))
            .Select(assignment => assignment.AccountId);
        var permissions = _db.AccountTechnicalPermissionAssignments.AsNoTracking()
            .Where(assignment => !assignment.IsDeleted && permissionIds.Contains(assignment.TechnicalPermissionId)
                && (!isRole && assignment.TechnicalPermissionId == rootId || removal && isRole
                    && assignment.Sources!.Any(source => !source.IsDeleted && source.RequestedTechnicalRoleId == rootId))
                && (assignment.DesiredState == TechnicalAccessAssignmentStates.Present
                    || removal && assignment.ObservedState == TechnicalAccessAssignmentStates.Present))
            .Select(assignment => assignment.AccountId);
        var accounts = roles.Union(permissions);
        return await _db.Accounts.AsNoTracking().Where(account => !account.IsDeleted && account.PersonId > 0
                && accounts.Contains(account.Id))
            .Select(account => account.PersonId!.Value).Distinct().OrderBy(id => id).ToArrayAsync(ct);
    }
}
