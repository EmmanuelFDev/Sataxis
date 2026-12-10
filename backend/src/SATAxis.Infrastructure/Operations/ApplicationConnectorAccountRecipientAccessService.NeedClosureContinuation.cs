using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    public async Task ReevaluateUnusedRecipientsByInternalIdAsync(long internalQueueItemId,
        CancellationToken cancellationToken = default)
    {
        var item = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == internalQueueItemId, cancellationToken);
        if (item?.Status is not (ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Cancelled)) return;

        // El ejecutor del Worker pospone este cierre hasta liberar la cola.
        // Incluye el retiro explícito, cuyo snapshot excluye el cierre por fin de necesidad.
        if (item.EntityType == nameof(AccessRemediationTask) && item.EntityId is > 0)
            await CompleteRetirementByInternalIdAsync(item.EntityId.Value, cancellationToken);

        var keys = (await _db.ExecutionQueueItemResources.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ExecutionQueueItemId == item.Id)
            .Select(x => x.ResourceKey).ToArrayAsync(cancellationToken)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (item.EntityId is > 0)
        {
            keys.Add(ExecutionQueueModelRegistration.EntityResourceKey(item.EntityType, item.EntityId.Value));
            if (item.EntityType == nameof(AccessRemediationTask))
            {
                var relationId = await AccessRemediationDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted && x.Id == item.EntityId)
                    .Select(x => x.AccountTechnicalConnectionId).SingleOrDefaultAsync(cancellationToken);
                if (relationId is > 0) keys.Add(AccessRemediationQueueResources.ForConnection(relationId.Value).ResourceKey);
            }
        }

        var connections = ReadIds("AccountTechnicalConnection:");
        var people = ReadModelIds(nameof(Person)).Concat(ReadIds("person-access:")).Distinct().ToArray();
        var accounts = ReadModelIds(nameof(Account));
        var connectors = ReadModelIds(nameof(Connector));
        var technicalConnections = ReadModelIds(nameof(TechnicalConnection));
        if (connections.Length + people.Length + accounts.Length + connectors.Length + technicalConnections.Length == 0) return;

        // Sólo conexiones alcanzadas por el trabajo que acaba de liberar sus
        // recursos y vínculos con una causa previa de cierre. Preparar una
        // identidad, por sí solo, no autoriza retirar un receptor vacío.
        var causes = new[] { "GovernedRoleRevoke", "GovernedPermissionRevoke",
            "GovernedApplicationConnectorAccountRecipientSynchronization" };
        // El candidato se revalida bajo la reserva del receptor en TryCloseUnusedRecipientAsync.
        var confirmedTasks = AccessRemediationDependencyQuery.ReadCommitted(_db).IgnoreQueryFilters();
        var candidates = await (from link in _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            join relation in _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                on link.AccountTechnicalConnectionId equals relation.Id
            where !link.IsDeleted && !relation.IsDeleted && link.RetirementSnapshotJson == "{}"
                && (connections.Contains(relation.Id) || people.Contains(link.PersonId)
                    || accounts.Contains(relation.AccountId) || connectors.Contains(relation.ConnectorId)
                    || technicalConnections.Contains(relation.TechnicalConnectionId))
                && confirmedTasks.Any(task => !task.IsDeleted && !task.IsDryRunOnly
                    && task.ApplicationConnectorAccountRecipientId == link.Id
                    && task.Status == AccessRemediationStatuses.Verified
                    && (causes.Contains(task.RemediationType)
                        || task.RemediationType == AccessRemediationTypes.RecipientClosureVerification
                        && _db.ExecutionQueueItems.Any(child => child.EntityType == nameof(AccessRemediationTask) && child.EntityId == task.Id
                            && _db.ExecutionQueueItems.Any(parent => parent.Id == child.ParentExecutionQueueItemId
                                && parent.JobType == ExecutionQueueTypes.AccountRecipientRetentionReview))))
            orderby relation.Id, link.Id
            select link.Id).ToArrayAsync(cancellationToken);
        foreach (var recipientId in candidates)
            await TryCloseUnusedRecipientAsync(recipientId, cancellationToken);

        long[] ReadModelIds(string entityType)
        {
            var example = ExecutionQueueModelRegistration.EntityResourceKey(entityType, 1);
            return ReadIds(example[..(example.LastIndexOf(':') + 1)]);
        }

        long[] ReadIds(string prefix)
        {
            var ids = new HashSet<long>();
            foreach (var key in keys)
                if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && long.TryParse(key.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                    && id > 0) ids.Add(id);
            return ids.ToArray();
        }
    }
}
