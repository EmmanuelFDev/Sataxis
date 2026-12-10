using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

internal static partial class AccessRemediationObservationTarget
{
    internal static async Task<IReadOnlyDictionary<long, ObservationTargetValidation>> ValidateAsync(
        SataxisDbContext db, IReadOnlyCollection<AccessRemediationTask> tasks, CancellationToken ct)
    {
        if (tasks.Count == 0) return new Dictionary<long, ObservationTargetValidation>();
        var context = await ReadTargetsAsync(db, tasks, ct);
        var result = new Dictionary<long, ObservationTargetValidation>();
        foreach (var task in tasks)
        {
            try { result[task.Id] = new(await FingerprintCoreAsync(db, task, context, ct, true), null); }
            catch (InvalidOperationException exception) { result[task.Id] = new(null, exception.Message); }
        }
        return result;
    }

    private static async Task<ObservationTargets> ReadTargetsAsync(SataxisDbContext db,
        IReadOnlyCollection<AccessRemediationTask> tasks, CancellationToken ct)
    {
        var recipientIds = tasks.Where(x => x.ApplicationConnectorAccountRecipientId.HasValue)
            .Select(x => x.ApplicationConnectorAccountRecipientId!.Value).Distinct().ToArray();
        var recipients = await db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && recipientIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var relationIds = tasks.Where(x => x.AccountTechnicalConnectionId.HasValue).Select(x => x.AccountTechnicalConnectionId!.Value)
            .Concat(recipients.Values.Select(x => x.AccountTechnicalConnectionId)).Distinct().ToArray();
        var relations = await db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && relationIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var applicationIds = tasks.Where(x => x.BusinessApplicationId.HasValue).Select(x => x.BusinessApplicationId!.Value).Distinct().ToArray();
        var connectorIds = tasks.Where(x => x.ConnectorId.HasValue).Select(x => x.ConnectorId!.Value).Distinct().ToArray();
        var definitions = await db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            .Include(x => x.Connector).ThenInclude(x => x.TechnicalConnection)
            .Where(x => applicationIds.Contains(x.BusinessApplicationId) && connectorIds.Contains(x.ConnectorId)).ToListAsync(ct);
        var permissionIds = tasks.Where(x => x.TechnicalPermissionId.HasValue).Select(x => x.TechnicalPermissionId!.Value).Distinct().ToArray();
        var roleIds = tasks.Where(x => x.TechnicalRoleId.HasValue).Select(x => x.TechnicalRoleId!.Value).Distinct().ToArray();
        var permissions = await db.TechnicalPermissions.AsNoTracking().Where(x => !x.IsDeleted && permissionIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ct);
        var roles = await db.TechnicalRoles.AsNoTracking().Where(x => !x.IsDeleted && roleIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var resourceIds = permissions.Values.Select(x => (long?)x.TechnicalAccessResourceId).Concat(roles.Values.Select(x => x.TechnicalAccessResourceId))
            .Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        var resources = await db.TechnicalAccessResources.AsNoTracking().Where(x => !x.IsDeleted && resourceIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ct);
        var accountIds = tasks.Where(x => x.AccountId.HasValue).Select(x => x.AccountId!.Value).Distinct().ToArray();
        var accounts = await db.Accounts.AsNoTracking().Where(x => !x.IsDeleted && accountIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        return new(recipients, relations, definitions, permissions, roles, resources, accounts);
    }

    private sealed record ObservationTargets(
        IReadOnlyDictionary<long, ApplicationConnectorAccountRecipient> Recipients,
        IReadOnlyDictionary<long, AccountTechnicalConnection> Relations,
        IReadOnlyList<BusinessApplicationConnector> Definitions,
        IReadOnlyDictionary<long, TechnicalPermission> Permissions,
        IReadOnlyDictionary<long, TechnicalRole> Roles,
        IReadOnlyDictionary<long, TechnicalAccessResource> Resources,
        IReadOnlyDictionary<long, Account> Accounts);
}
