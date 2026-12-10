using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Operations;
using System.Data;

namespace SATAxis.Infrastructure.Services;

public sealed class AccountTechnicalPermissionAssignmentExpirationService
{
    private readonly SataxisDbContext _db;
    private readonly IApplicationConnectorAccountRecipientAccessService _applicationConnectorAccountRecipientAccess;
    private readonly TechnicalAccessAssignmentStateService _assignmentState;

    public AccountTechnicalPermissionAssignmentExpirationService(
        SataxisDbContext db,
        IApplicationConnectorAccountRecipientAccessService applicationConnectorAccountRecipientAccess,
        TechnicalAccessAssignmentStateService? assignmentState = null
    )
    {
        _db = db;
        _applicationConnectorAccountRecipientAccess = applicationConnectorAccountRecipientAccess;
        _assignmentState = assignmentState ?? new TechnicalAccessAssignmentStateService(db);
    }

    public async Task<int> DiscoverDueAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken = default
    )
    {
        // El sondeo puede esperar escrituras ajenas, pero no debe hacerlo reteniendo
        // la reserva global. La operación autoritativa vuelve a leer dentro de la transacción.
        if (_db.Database.CurrentTransaction is null
            && !await _assignmentState.HasDueJustificationsAsync(now, cancellationToken))
            return 0;

        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var scopes = await _assignmentState.ExpireDueJustificationsAsync(
                now,
                maximumSources: 100,
                ct);

            var generatedTasks = 0;
            var previousDeferral = _db.DeferOrganizationalResults;
            var previousTasks = _db.DeferredOrganizationalResultTasks.ToHashSet();
            Guid[] deferredTasks = [];
            _db.DeferOrganizationalResults = true;
            try
            {
                foreach (var (target, scope) in scopes)
                {
                    var origin = await TechnicalAccessExpirationRegistration.RecordAsync(_db, target.PersonId, target.AccountId, scope, now, ct);
                    generatedTasks += await _applicationConnectorAccountRecipientAccess.SynchronizePolicyAccountsByInternalIdAsync(
                        target.PersonId,
                        "Reconciliación automática por vencimiento de fuentes justificantes de acceso técnico.",
                        ct,
                        internalOriginExecutionQueueItemId: origin.Id,
                        reconciliationScope: scope with { GrantTechnicalRoleIds = [], GrantTechnicalPermissionIds = [] });
                    await TechnicalAccessExpirationRegistration.CaptureNoticeAsync(_db, origin, ct);
                }
            }
            finally
            {
                _db.DeferOrganizationalResults = previousDeferral;
                if (!previousDeferral)
                {
                    deferredTasks = _db.DeferredOrganizationalResultTasks.Except(previousTasks).ToArray();
                    _db.DeferredOrganizationalResultTasks.ExceptWith(deferredTasks);
                }
            }
            if (!previousDeferral && deferredTasks.Length > 0)
            {
                var changes = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                    .Where(task => deferredTasks.Contains(task.PublicId)).ToArrayAsync(ct);
                await FormalCatalogNotice.PublishChangesAsync(_db, changes, ct);
                await NotificationPublicationPersistence.PublishDeferredGovernedResultsAsync(_db, changes, ct);
                await _db.SaveChangesAsync(ct);
            }

            return generatedTasks;
        }, cancellationToken, IsolationLevel.Serializable);
    }
}
