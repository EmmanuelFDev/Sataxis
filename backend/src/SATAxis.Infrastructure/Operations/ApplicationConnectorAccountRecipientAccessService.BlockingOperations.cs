using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private async Task<bool> HasOtherRecipientBlockingOperationsAsync(ApplicationConnectorAccountRecipient link,
        Account account, AccountTechnicalConnection relation, BusinessApplicationConnector target,
        long? reconciledOriginId, CancellationToken ct)
    {
        var personResource = "person-access:" + link.PersonId.ToString("D20", CultureInfo.InvariantCulture);
        var personEntityResource = ExecutionQueueModelRegistration.EntityResourceKey(nameof(Person), link.PersonId);
        var relatedResources = new[] { personResource, personEntityResource, AccessRemediationQueueResources.ForConnection(relation.Id).ResourceKey,
            ExecutionQueueModelRegistration.EntityResourceKey(nameof(Account), account.Id),
            ExecutionQueueModelRegistration.EntityResourceKey(nameof(Connector), target.ConnectorId),
            ExecutionQueueModelRegistration.EntityResourceKey(nameof(TechnicalConnection), relation.TechnicalConnectionId) };
        if (await (from reservation in _db.ExecutionQueueItemResources.AsNoTracking().IgnoreQueryFilters()
                   join queue in ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                       on reservation.ExecutionQueueItemId equals queue.Id
                   where !reservation.IsDeleted && !queue.IsDeleted && queue.Id != reconciledOriginId
                       && relatedResources.Contains(reservation.ResourceKey)
                       && queue.Status != ExecutionQueueStatuses.Completed && queue.Status != ExecutionQueueStatuses.Cancelled
                       // El Worker todavía conserva su lease al publicar la verificación.
                       && !(queue.EntityType == nameof(AccessRemediationTask)
                           && _db.AccessRemediationTasks.IgnoreQueryFilters().Any(task => !task.IsDeleted
                               && task.Id == queue.EntityId && task.Status == AccessRemediationStatuses.Verified))
                   select queue.Id).AnyAsync(ct)) return true;
        if (await _db.ConnectorRuns.AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
            && x.ConnectorId == target.ConnectorId && !x.DryRun && x.Status == "Running", ct)) return true;
        return false;
    }
}
