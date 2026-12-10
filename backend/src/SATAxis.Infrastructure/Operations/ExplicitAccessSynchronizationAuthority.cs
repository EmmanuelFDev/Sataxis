using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class ExplicitAccessSynchronizationAuthority
{
    internal static Task<bool> HasOriginAsync(SataxisDbContext db, AccessRemediationTask task, CancellationToken ct)
        => (from link in db.AccessRemediationTaskOrigins.AsNoTracking().IgnoreQueryFilters()
            join origin in ExecutionQueueDependencyQuery.ReadCommitted(db) on link.ExecutionQueueItemId equals origin.Id
            where !link.IsDeleted && !origin.IsDeleted && link.AccessRemediationTaskId == task.Id
                && origin.RequestSource == ApplicationConnectorAccountRecipientAccessService.ExplicitSynchronizationSource
            select link.Id).AnyAsync(ct);

    internal static async Task<(long OriginId, AccountAccessSynchronizationTarget Target,
        PolicyAccessReconciliationScope Scope)?> FindAsync(
        SataxisDbContext db, AccessRemediationTask task, CancellationToken ct)
    {
        if (task.PersonId is not long personId || task.AccountId is not long accountId
            || task.ConnectorId is not long connectorId || task.BusinessApplicationId is not long applicationId
            || task.AccountTechnicalConnectionId is not long identityId || task.IsDeleted || task.IsDryRunOnly)
            return null;
        var origins = await (from link in db.AccessRemediationTaskOrigins.AsNoTracking().IgnoreQueryFilters()
            join origin in ExecutionQueueDependencyQuery.ReadCommitted(db) on link.ExecutionQueueItemId equals origin.Id
            where !link.IsDeleted && !origin.IsDeleted && link.AccessRemediationTaskId == task.Id
                && origin.RequestSource == ApplicationConnectorAccountRecipientAccessService.ExplicitSynchronizationSource
                && origin.EntityType == nameof(Person) && origin.EntityId == personId
                && origin.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && origin.Status == ExecutionQueueStatuses.Completed
            select new { origin.Id, origin.ResultJson }).ToArrayAsync(ct);
        foreach (var origin in origins)
        {
            PolicyAccessReconciliationCheckpoint? checkpoint;
            try { checkpoint = PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson); }
            catch (JsonException) { continue; }
            if (checkpoint?.EntityType != nameof(Person) || checkpoint.EntityId != personId
                || !checkpoint.PersonScopes.TryGetValue(personId, out var scope)
                || scope.SynchronizationTargets is null || scope.AccountIds?.Contains(accountId) != true)
                continue;
            var targets = scope.SynchronizationTargets.Where(x => x.AccountId == accountId
                && x.AccountTechnicalConnectionId == identityId && x.ConnectorId == connectorId
                && x.BusinessApplicationId == applicationId
                && x.ApplicationConnectorAccountRecipientId == task.ApplicationConnectorAccountRecipientId).ToArray();
            if (targets.Length != 1) continue;
            var target = targets[0];
            var current = await (
                from identity in db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                join account in db.Accounts.AsNoTracking().IgnoreQueryFilters() on identity.AccountId equals account.Id
                join connector in db.Connectors.AsNoTracking().IgnoreQueryFilters() on identity.ConnectorId equals connector.Id
                join connection in db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters() on connector.TechnicalConnectionId equals connection.Id
                join applicationConnector in db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters() on connector.Id equals applicationConnector.ConnectorId
                join application in db.BusinessApplications.AsNoTracking().IgnoreQueryFilters() on applicationConnector.BusinessApplicationId equals application.Id
                where !identity.IsDeleted && !account.IsDeleted && !connector.IsDeleted && !connection.IsDeleted
                    && !applicationConnector.IsDeleted && !application.IsDeleted
                    && identity.Id == identityId && account.Id == accountId && account.PersonId == personId
                    && connector.Id == connectorId && connection.Id == target.TechnicalConnectionId
                    && identity.TechnicalConnectionId == connection.Id
                    && account.TechnicalPlatformId == connection.TechnicalPlatformId && application.Id == applicationId
                select identity.Id).AnyAsync(ct);
            if (current) return (origin.Id, target, scope);
        }
        return null;
    }
}
