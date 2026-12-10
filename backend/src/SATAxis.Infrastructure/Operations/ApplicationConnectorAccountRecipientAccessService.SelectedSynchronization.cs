using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private async Task<PolicyAccessReconciliationResult> QueueSelectedSynchronizationAsync(
        Person person, string reason, AccountAccessSynchronizationSelection selection, CancellationToken cancellationToken)
    {
        if (selection.GetValidationError() is string error)
            throw new InvalidOperationException(error);
        if (_executionQueue is null)
            throw new InvalidOperationException("No está disponible la cola para registrar la sincronización.");

        var progress = new PolicyAccessReconciliationProgress();
        var generated = 0;
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            // La comprobación de solapamiento y el registro forman una sola sección crítica.
            // Adquirir antes de las lecturas evita que dos transacciones Serializable se bloqueen al registrar.
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var targets = await GetSynchronizationTargetsByInternalIdAsync(person.Id, selection, ct);
            generated = await QueueSynchronizationTargetsAsync(person, targets, reason.Trim(), null, null,
                progress, ct, includeInactiveCatalogTargets: true, applicationScope: selection.ApplicationScope);
        }, cancellationToken);
        return progress.Build(person, generated, emptyScope: progress.EvaluatedRecipients == 0 && progress.Issues.Count == 0);
    }

    public async Task<IReadOnlyList<AccountAccessSynchronizationTarget>> GetSynchronizationTargetsByInternalIdAsync(
        long internalPersonId, AccountAccessSynchronizationSelection selection, CancellationToken ct = default)
    {
        var personId = internalPersonId;
        if (selection.GetValidationError() is string error) throw new InvalidOperationException(error);
        var requestedIds = selection.AccountIds?.Distinct().ToArray();
        var accounts = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.PersonId == personId
                && (requestedIds == null || requestedIds.Contains(x.PublicId)))
            .Select(x => new { x.Id, x.PublicId }).ToArrayAsync(ct);
        if (requestedIds is not null && accounts.Length != requestedIds.Length)
            throw new InvalidOperationException("Una Cuenta seleccionada no pertenece a la Identidad o dejó de estar disponible.");
        var accountIds = accounts.Select(x => x.Id).ToArray();
        var destinations = await (
            from identity in _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            join account in _db.Accounts.AsNoTracking().IgnoreQueryFilters() on identity.AccountId equals account.Id
            join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on identity.ConnectorId equals connector.Id
            join connection in _db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters() on identity.TechnicalConnectionId equals connection.Id
            join applicationConnector in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters() on connector.Id equals applicationConnector.ConnectorId
            join application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters() on applicationConnector.BusinessApplicationId equals application.Id
            where !identity.IsDeleted && !account.IsDeleted && !connector.IsDeleted && !connection.IsDeleted
                && !applicationConnector.IsDeleted && !application.IsDeleted && account.PersonId == personId
                && accountIds.Contains(account.Id) && connector.TechnicalConnectionId == connection.Id
                && account.TechnicalPlatformId == connection.TechnicalPlatformId
            select new { AccountId = account.Id, IdentityId = identity.Id, ConnectionId = connection.Id,
                ConnectorId = connector.Id, ApplicationId = application.Id, ApplicationConnectorId = applicationConnector.Id })
            .ToArrayAsync(ct);
        var identityIds = destinations.Select(x => x.IdentityId).Distinct().ToArray();
        var recipients = await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.PersonId == personId && identityIds.Contains(x.AccountTechnicalConnectionId)
                && ActiveEntityStatuses.Contains(x.Status))
            .Select(x => new { x.Id, x.AccountTechnicalConnectionId, x.BusinessApplicationConnectorId })
            .ToArrayAsync(ct);
        var targets = new List<AccountAccessSynchronizationTarget>();
        foreach (var destination in destinations)
        {
            var matching = recipients.Where(x => x.AccountTechnicalConnectionId == destination.IdentityId
                && x.BusinessApplicationConnectorId == destination.ApplicationConnectorId).ToArray();
            if (matching.Length > 1)
                throw new InvalidOperationException("La Cuenta tiene una relación receptora ambigua dentro del alcance.");
            var recipientId = matching.SingleOrDefault()?.Id;
            if (selection.ApplicationScope == AccountAccessSynchronizationSelection.LinkedApplications && recipientId is null)
                continue;
            targets.Add(new(destination.AccountId, destination.IdentityId, destination.ConnectionId,
                destination.ConnectorId, destination.ApplicationId, recipientId));
        }

        return targets;
    }

    public async Task<PolicyAccessReconciliationResult> QueueAuthorizedSynchronizationByInternalIdAsync(
        long internalPersonId, IReadOnlyList<AccountAccessSynchronizationTarget> targets, string applicationScope,
        string reason, long? internalAuthorizingTaskId, CancellationToken ct = default)
    {
        var personId = internalPersonId;
        var authorizingTaskId = internalAuthorizingTaskId;
        var person = await _db.Persons.IgnoreQueryFilters().SingleAsync(x => x.Id == personId && !x.IsDeleted && !x.CreationPending, ct);
        if (authorizingTaskId.HasValue) await ModelChangeApprovalGate.RequireAsync(_db, authorizingTaskId.Value, ct);
        foreach (var accountId in targets.Select(x => x.AccountId).Distinct())
            if (await ValidateAccountMutationAsync(accountId, ct, authorizingTaskId) is { } blocked)
                throw new InvalidOperationException("Una Cuenta del alcance tiene un cambio o retiro pendiente. Espere su resolución antes de sincronizar.");
        var progress = new PolicyAccessReconciliationProgress();
        var generated = await QueueSynchronizationTargetsAsync(person, targets, reason, null, null, progress, ct,
            includeInactiveCatalogTargets: true, applicationScope: applicationScope, authorizationOriginId: authorizingTaskId);
        var result = progress.Build(person, generated, emptyScope: targets.Count == 0);
        if (result.Outcome == "NeedsAttention") throw new InvalidOperationException(result.Message);
        return result;
    }
}
