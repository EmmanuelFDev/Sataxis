using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

/// <summary>Conserva un destino físico todavía requerido mediante otra representación del catálogo.</summary>
internal static class SharedPhysicalAccessRequirement
{
    internal static async Task<string[]> FindAsync(SataxisDbContext db, long accountId, long? roleId,
        long? permissionId, CancellationToken token)
    {
        var permission = permissionId.HasValue
            ? await db.TechnicalPermissions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == permissionId, token) : null;
        var role = roleId.HasValue
            ? await db.TechnicalRoles.AsNoTracking().SingleOrDefaultAsync(x => x.Id == roleId, token) : null;
        var connectorId = permission?.ConnectorId ?? role?.ConnectorId;
        var resourceId = permission?.TechnicalAccessResourceId ?? role?.TechnicalAccessResourceId;
        if (!connectorId.HasValue || !resourceId.HasValue) return [];
        var identity = await db.AccountTechnicalConnections.AsNoTracking()
            .SingleOrDefaultAsync(x => x.AccountId == accountId && x.ConnectorId == connectorId, token);
        if (identity is null || string.IsNullOrWhiteSpace(identity.ExternalAccountId)) return [];
        var resource = await db.TechnicalAccessResources.AsNoTracking().SingleOrDefaultAsync(x => x.Id == resourceId, token);
        if (resource is null || resource.TechnicalConnectionId != identity.TechnicalConnectionId) return [];
        var right = permission?.AccessRight ?? role?.AccessRight ?? "";
        var action = permission?.Action ?? role?.Action ?? "";
        var provider = await db.TechnicalConnections.AsNoTracking().Where(x => x.Id == identity.TechnicalConnectionId)
            .Select(x => x.Type).SingleOrDefaultAsync(token);
        var sapRoleAssignment = action == "SapRoleProfile" && identity.ExternalAccountIdType == "SapClientUserName"
            && resource.ExternalReferenceType == "SapRole"
            && provider is TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana;
        var objectKey = AccountIdentityContinuity.PhysicalObjectKey(identity, provider);

        // El filtro SQL sólo reduce candidatos; la igualdad final es ordinal y conserva el tipo.
        var candidates = await db.AccountTechnicalConnections.AsNoTracking()
            .Where(x => x.TechnicalConnectionId == identity.TechnicalConnectionId
                && x.ExternalAccountId == identity.ExternalAccountId).ToArrayAsync(token);
        var equivalent = candidates.Where(x => string.Equals(x.ExternalAccountId, identity.ExternalAccountId, StringComparison.Ordinal)
                && x.ExternalAccountIdType == identity.ExternalAccountIdType
                // La continuidad evita una revocación. No reasocia la Cuenta ni autoriza un otorgamiento.
                && (sapRoleAssignment || x.ExternalScope == identity.ExternalScope
                    || objectKey is not null && AccountIdentityContinuity.PhysicalObjectKey(x, provider) == objectKey))
            .Select(x => (x.AccountId, x.ConnectorId)).ToHashSet();
        var accountIds = equivalent.Select(x => x.AccountId).Distinct().ToArray();
        var connectorIds = equivalent.Select(x => x.ConnectorId).Distinct().ToArray();
        var resourceIds = await db.TechnicalAccessResources.AsNoTracking()
            .Where(x => x.TechnicalConnectionId == identity.TechnicalConnectionId
                && (x.Id == resourceId || resource.ResolvedExternalReference != ""
                    && x.ResolvedExternalReference == resource.ResolvedExternalReference
                    && x.ResolvedExternalReferenceType == resource.ResolvedExternalReferenceType))
            .Select(x => x.Id).ToArrayAsync(token);
        var now = DateTimeOffset.UtcNow;
        // En SAP la asignación está definida por el rol PFCG; AccessRight no es un parámetro del RFC.
        var permissionSources = await (from source in db.AccountTechnicalPermissionAssignmentSources.AsNoTracking()
            join assignment in db.AccountTechnicalPermissionAssignments on source.AccountTechnicalPermissionAssignmentId equals assignment.Id
            join access in db.TechnicalPermissions on assignment.TechnicalPermissionId equals access.Id
            where source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                && source.Status == TechnicalAccessAssignmentSourceStatuses.Active && source.ClosedAt == null
                && source.ValidFrom <= now && (source.ValidUntil == null || source.ValidUntil > now)
                && accountIds.Contains(assignment.AccountId) && connectorIds.Contains(access.ConnectorId)
                && resourceIds.Contains(access.TechnicalAccessResourceId) && (sapRoleAssignment || access.AccessRight == right) && access.Action == action
            // Una revisión anterior del mismo Conector SAP puede identificar otra Cuenta
            // con el mismo mandante y usuario. Excluir sólo la asignación que se retira.
                && (assignment.AccountId != accountId || access.Id != permissionId)
            select new { assignment.AccountId, access.ConnectorId, source.SourceName }).ToArrayAsync(token);
        var names = permissionSources.Where(x => equivalent.Contains((x.AccountId, x.ConnectorId)))
            .Select(x => x.SourceName).ToList();
        {
            var roleSources = await (from source in db.AccountTechnicalRoleAssignmentSources.AsNoTracking()
                join assignment in db.AccountTechnicalRoleAssignments on source.AccountTechnicalRoleAssignmentId equals assignment.Id
                join access in db.TechnicalRoles on assignment.TechnicalRoleId equals access.Id
                where source.SourceCategory == TechnicalAccessAssignmentSourceCategories.Justification
                    && source.Status == TechnicalAccessAssignmentSourceStatuses.Active && source.ClosedAt == null
                    && source.ValidFrom <= now && (source.ValidUntil == null || source.ValidUntil > now)
                    && accountIds.Contains(assignment.AccountId) && access.ConnectorId.HasValue && connectorIds.Contains(access.ConnectorId.Value)
                    && access.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement
                    && (sapRoleAssignment || access.AccessRight == right) && access.Action == action
                    && access.TechnicalAccessResourceId != null && resourceIds.Contains(access.TechnicalAccessResourceId.Value)
                    && (assignment.AccountId != accountId || access.Id != roleId)
                select new { assignment.AccountId, ConnectorId = access.ConnectorId!.Value, source.SourceName }).ToArrayAsync(token);
            names.AddRange(roleSources.Where(x => equivalent.Contains((x.AccountId, x.ConnectorId))).Select(x => x.SourceName));
        }
        return names.Select(x => string.IsNullOrWhiteSpace(x) ? "Otro origen vigente del mismo acceso físico" : x)
            .Distinct(StringComparer.Ordinal).ToArray();
    }
}
