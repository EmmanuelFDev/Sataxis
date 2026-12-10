using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private async Task AddDirectAssignmentTargetsAsync(EffectiveAccessCalculation calculation,
        IDictionary<(string Kind, long Id), ExpectedPhysicalTarget> targets, long applicationId,
        long platformId, long accountId, long? connectorId, CancellationToken ct)
    {
        // El cálculo ya limita las causas a la Identidad vigente. Se relee la fuente tipada:
        // convertirla en EffectiveAccessOrigin crearía otra autorización y perdería su identidad.
        var roleSourceIds = calculation.Roles.SelectMany(x => x.ExpectedOrigins)
            .Where(x => x.SourceType == "TechnicalAssignmentSource" && x.AccountId == accountId
                && !x.ParentTechnicalRoleId.HasValue).Select(x => x.SourceId).Distinct().ToArray();
        var permissionSourceIds = calculation.Permissions.SelectMany(x => x.ExpectedOrigins)
            .Where(x => x.SourceType == "TechnicalAssignmentSource" && x.AccountId == accountId
                && !x.ParentTechnicalRoleId.HasValue).Select(x => x.SourceId).Distinct().ToArray();
        var now = DateTimeOffset.UtcNow;
        if (roleSourceIds.Length > 0)
        {
            var rows = await (from source in _db.AccountTechnicalRoleAssignmentSources.AsNoTracking()
                join assignment in _db.AccountTechnicalRoleAssignments on source.AccountTechnicalRoleAssignmentId equals assignment.Id
                join role in _db.TechnicalRoles on assignment.TechnicalRoleId equals role.Id
                join connector in _db.Connectors on role.ConnectorId equals connector.Id
                where roleSourceIds.Contains(source.Id) && !source.IsDeleted && !assignment.IsDeleted
                    && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                    && source.Status == TechnicalAccessAssignmentSourceStatuses.Active && source.ClosedAt == null
                    && source.ValidFrom <= now && (source.ValidUntil == null || source.ValidUntil > now)
                    && assignment.AccountId == accountId && !role.IsDeleted && !connector.IsDeleted
                    && role.BusinessApplicationId == applicationId && ActiveEntityStatuses.Contains(role.Status)
                    && ActiveEntityStatuses.Contains(connector.Status) && (!connectorId.HasValue || connector.Id == connectorId)
                    && connector.TechnicalConnection.TechnicalPlatformId == platformId
                select new { assignment.TechnicalRoleId, Source = source }).ToArrayAsync(ct);
            foreach (var group in rows.GroupBy(x => x.TechnicalRoleId))
                MergeExpectedTarget(targets, new(TechnicalRoleResolvedKinds.TechnicalRole, group.Key,
                    group.Select(x => DirectSource(x.Source)).ToArray()));
        }
        if (permissionSourceIds.Length > 0)
        {
            var rows = await (from source in _db.AccountTechnicalPermissionAssignmentSources.AsNoTracking()
                join assignment in _db.AccountTechnicalPermissionAssignments on source.AccountTechnicalPermissionAssignmentId equals assignment.Id
                join permission in _db.TechnicalPermissions on assignment.TechnicalPermissionId equals permission.Id
                join connector in _db.Connectors on permission.ConnectorId equals connector.Id
                where permissionSourceIds.Contains(source.Id) && !source.IsDeleted && !assignment.IsDeleted
                    && source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                    && source.Status == TechnicalAccessAssignmentSourceStatuses.Active && source.ClosedAt == null
                    && source.ValidFrom <= now && (source.ValidUntil == null || source.ValidUntil > now)
                    && assignment.AccountId == accountId && !permission.IsDeleted && !connector.IsDeleted
                    && permission.BusinessApplicationId == applicationId && ActiveEntityStatuses.Contains(permission.Status)
                    && ActiveEntityStatuses.Contains(connector.Status) && (!connectorId.HasValue || connector.Id == connectorId)
                    && connector.TechnicalConnection.TechnicalPlatformId == platformId
                select new { assignment.TechnicalPermissionId, Source = source }).ToArrayAsync(ct);
            foreach (var group in rows.GroupBy(x => x.TechnicalPermissionId))
                MergeExpectedTarget(targets, new(TechnicalRoleResolvedKinds.TechnicalPermission, group.Key,
                    group.Select(x => DirectSource(x.Source)).ToArray()));
        }
    }

    private static TechnicalAccessAssignmentSourceContext DirectSource(AccountTechnicalRoleAssignmentSource source)
        => new(source.SourceCategory, source.SourceType, source.SourceReference, source.SourceName, source.Reason,
            source.ValidUntil, source.CorrelationId, source.EvidenceReference, source.SourceRouteKey,
            source.RequestedTechnicalRoleId, source.ResolutionFingerprint, source.ResolutionPathsJson);

    private static TechnicalAccessAssignmentSourceContext DirectSource(AccountTechnicalPermissionAssignmentSource source)
        => new(source.SourceCategory, source.SourceType, source.SourceReference, source.SourceName, source.Reason,
            source.ValidUntil, source.CorrelationId, source.EvidenceReference, source.SourceRouteKey,
            source.RequestedTechnicalRoleId, source.ResolutionFingerprint, source.ResolutionPathsJson);
}
