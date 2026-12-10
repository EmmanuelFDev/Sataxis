using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.AccountDiscovery;

public sealed partial class AccountDiscoveryService
{
    public async Task<IReadOnlyList<AccountDiscoveryExecutionView>> ReadRunAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        using var readBudget=SATAxis.Infrastructure.Persistence.ReportReadBudget.Begin();
        var rows = await (from execution in db.AccountDiscoveryExecutions.AsNoTracking()
            join run in db.CertificationCampaignRuns.AsNoTracking() on execution.CertificationCampaignRunId equals run.Id
            join connector in db.Connectors.IgnoreQueryFilters().AsNoTracking() on execution.ConnectorId equals connector.Id
            where run.PublicId == runId orderby connector.Code
            select new { execution, connector.PublicId, connector.Name }).ToArrayAsync(cancellationToken);
        return rows.Select(x => new AccountDiscoveryExecutionView(x.execution.PublicId, x.PublicId, x.Name,
            x.execution.Status, x.execution.Error, Deserialize<AccountPolicyView>(x.execution.PolicySnapshotJson),
            x.execution.SourceRevision, x.execution.ExternalScope, x.execution.ExternalAccountIdType,
            Deserialize<AccountDiscoveryCoverage[]>(x.execution.PersonCoverageJson), x.execution.EnumeratedCount,
            x.execution.ComparedCount, x.execution.BatchCount, x.execution.ElapsedMilliseconds,
            x.execution.EnumerationComplete, x.execution.StartedAt, x.execution.FinishedAt, x.execution.InheritedExecutionId)).ToArray();
    }

    public async Task<AccountDiscoveryObservationPage> ReadObservationsAsync(Guid executionId, int page, int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (page < 1 || pageSize is < 1 or > 100) throw new AccountNamePolicyException("La página debe ser positiva y admitir entre 1 y 100 observaciones.");
        using var readBudget=SATAxis.Infrastructure.Persistence.ReportReadBudget.Begin();
        var execution = await db.AccountDiscoveryExecutions.AsNoTracking().Where(x => x.PublicId == executionId)
            .Select(x=>new{x.Id,x.ConnectorId,x.ExternalScope,x.ExternalAccountIdType}).SingleOrDefaultAsync(cancellationToken)
            ?? throw new KeyNotFoundException("No se encontró el descubrimiento solicitado.");
        var query = db.AccountDiscoveryObservations.AsNoTracking().Where(x => x.AccountDiscoveryExecutionId == execution.Id
            && x.Status != AccountDiscoveryEvidenceStatuses.HistoricalAccountAbsent);
        var count = await query.CountAsync(cancellationToken);
        var rows = await query.OrderBy(x => x.Id).Skip(checked((page - 1) * pageSize)).Take(pageSize).ToArrayAsync(cancellationToken);
        var personPublicIds = rows.SelectMany(x => Deserialize<Guid[]>(x.CandidatePersonIdsJson)).Distinct().ToArray();
        var frozenInputs = await ReadDiscoveryPageInputsAsync(execution.Id,personPublicIds,cancellationToken);
        var people = await db.Persons.IgnoreQueryFilters().AsNoTracking().Where(x => personPublicIds.Contains(x.PublicId))
            .Select(x=>new{x.Id,x.PublicId,x.FirstName,x.LastName}).ToDictionaryAsync(x => x.PublicId, cancellationToken);
        var accountIds = rows.Where(x => x.AccountId.HasValue).Select(x => x.AccountId!.Value).ToArray();
        var accounts = await db.Accounts.IgnoreQueryFilters().AsNoTracking().Where(x => accountIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.PublicId, cancellationToken);
        var items = new List<AccountDiscoveryObservationView>();
        var externalIds = rows.Select(x => x.ExternalAccountId).ToArray();
        var history = await (from decision in db.AccountOwnershipResolutions.AsNoTracking()
            join previous in db.AccountDiscoveryObservations.AsNoTracking() on decision.AccountDiscoveryObservationId equals previous.Id
            join origin in db.AccountDiscoveryExecutions.AsNoTracking() on previous.AccountDiscoveryExecutionId equals origin.Id
            join person in db.Persons.IgnoreQueryFilters().AsNoTracking() on decision.PersonId equals person.Id
            join actor in db.SysUsers.IgnoreQueryFilters().AsNoTracking() on decision.DecidedBySysUserId equals actor.Id
            where origin.ConnectorId == execution.ConnectorId && origin.ExternalScope == execution.ExternalScope
                && origin.ExternalAccountIdType == execution.ExternalAccountIdType && externalIds.Contains(previous.ExternalAccountId)
            orderby decision.Id descending
            select new { previous.ExternalAccountId, Resolution = new AccountOwnershipResolutionView(decision.PublicId, person.PublicId,
                actor.PublicId, actor.Username, decision.DecidedAt, decision.Reason, decision.DependencyRevision,
                (person.FirstName + " " + person.LastName).Trim()) }).ToArrayAsync(cancellationToken);
        var historyByAccount = history.ToLookup(x => x.ExternalAccountId, x => x.Resolution);
        foreach (var row in rows)
        {
            var decisions = historyByAccount[row.ExternalAccountId].ToArray();
            items.Add(new(row.PublicId, row.RowVersion, row.ExternalAccountId, row.AccountName, row.Status,
                row.Message, row.DependencyRevision, Deserialize<Guid[]>(row.CandidatePersonIdsJson).Select(id =>
                    new AccountDiscoveryCandidateView(id, people.TryGetValue(id, out var person) ? $"{person.FirstName} {person.LastName}" : "Identidad no disponible",
                        frozenInputs.TryGetValue(id,out var input)?input:throw new AccountNamePolicyException("La captura histórica no contiene insumos para una Identidad candidata."))).ToArray(), people.Values.FirstOrDefault(x => x.Id == row.PersonId)?.PublicId,
                row.AccountId.HasValue ? accounts.GetValueOrDefault(row.AccountId.Value) : null, decisions));
        }
        return new(items, count, page, pageSize);
    }

    public async Task<AccountOwnershipResolutionView> ResolveAsync(Guid observationId, ResolveAccountOwnershipRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 4000)
            throw new AccountNamePolicyException("Indique un motivo de resolución de hasta 4000 caracteres.");
        var observation = await db.AccountDiscoveryObservations.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == observationId, cancellationToken)
            ?? throw new KeyNotFoundException("No se encontró la observación de Cuenta.");
        var execution = await db.AccountDiscoveryExecutions.AsNoTracking().SingleAsync(x => x.Id == observation.AccountDiscoveryExecutionId, cancellationToken);
        if (observation.Status != "Ambiguous" || observation.AccountId.HasValue)
            throw new AccountNamePolicyException("Sólo se puede resolver una observación con titularidad ambigua sin atribución aplicada.");
        var frozenPolicy = Deserialize<AccountPolicyView>(execution.PolicySnapshotJson);
        var currentPolicy = await policies.ReadAsync(frozenPolicy.ConnectorId, cancellationToken);
        if (frozenPolicy.Policy is null || frozenPolicy.Revision != currentPolicy.Revision)
            throw new AccountNamePolicyException("La política cambió; inicie una nueva ejecución antes de resolver esta Cuenta.");
        var source = await sources.LoadAsync(execution.ConnectorId, cancellationToken);
        var identity = new EnumeratedAccountIdentity(observation.ExternalAccountId, observation.AccountName);
        if (source.Revision != execution.SourceRevision || !await sources.VerifyAsync(source, identity, cancellationToken))
            throw new AccountNamePolicyException("El objeto externo o su origen cambió; inicie una nueva ejecución.");
        var currentInputs = await inputs.ReadAsync(frozenPolicy.Policy, cancellationToken);
        var candidates = Deserialize<Guid[]>(observation.CandidatePersonIdsJson).ToHashSet();
        var result = await comparison.CompareAsync(SingleIdentity(identity), currentInputs, candidates, cancellationToken);
        var match = result.Matches.SingleOrDefault();
        var plan = new Plan(execution, frozenPolicy, currentInputs, candidates,
            Deserialize<Guid[]>(execution.ApplicationIdsJson), source);
        if (!result.EnumerationComplete || match?.Status != "Ambiguous" || !match.CandidatePersonIds.Contains(request.PersonId)
            || DependencyRevision(plan, match) != observation.DependencyRevision)
            throw new AccountNamePolicyException("Cambiaron los titulares posibles o sus entradas de identificación. Inicie una nueva ejecución.");
        return await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            var current = await db.AccountDiscoveryObservations.AsNoTracking().SingleAsync(x => x.Id == observation.Id, ct);
            if (request.RowVersion is null || !current.RowVersion.SequenceEqual(request.RowVersion))
                throw new DbUpdateConcurrencyException("La observación cambió; recargue antes de resolver.");
            if ((await policies.ReadAsync(frozenPolicy.ConnectorId, ct)).Revision != frozenPolicy.Revision
                || (await sources.LoadAsync(execution.ConnectorId, ct)).Revision != source.Revision
                || PopulationRevision(await inputs.ReadAsync(frozenPolicy.Policy, ct)) != PopulationRevision(currentInputs))
                throw new AccountNamePolicyException("Cambió una dependencia durante la revisión. La decisión no se registró.");
            var history = await ReadResolutionHistoryAsync(execution, observation, ct);
            if (history.FirstOrDefault()?.Id != request.PreviousResolutionId)
                throw new DbUpdateConcurrencyException("Otra identidad registró una resolución. Recargue antes de guardar.");
            var actorPublicId = currentUser?.SysUserPublicId;
            var actor = await db.SysUsers.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == actorPublicId && x.IsActive, ct)
                ?? throw new AccountNamePolicyException("Se requiere un Usuario del Sistema activo para registrar la resolución.");
            var person = await db.Persons.AsNoTracking().SingleAsync(x => x.PublicId == request.PersonId, ct);
            var conflictingOwner = await db.AccountTechnicalConnections.IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(x => x.ConnectorId == execution.ConnectorId && x.ExternalScope == execution.ExternalScope
                    && x.ExternalAccountIdType == execution.ExternalAccountIdType && x.ExternalAccountId == observation.ExternalAccountId
                    && x.Account!.PersonId.HasValue && x.Account.PersonId != person.Id, ct);
            if (conflictingOwner) throw new AccountNamePolicyException("El objeto ya tiene otro titular registrado. Esta resolución no puede transferirlo.");
            var decision = new AccountOwnershipResolution { AccountDiscoveryObservationId = observation.Id, PersonId = person.Id,
                DecidedBySysUserId = actor.Id, Reason = request.Reason.Trim(), DependencyRevision = observation.DependencyRevision };
            db.AccountOwnershipResolutions.Add(decision); await db.SaveChangesAsync(ct);
            await audit.WriteOperationReasonAsync("ResolveAmbiguousAccountOwnership", nameof(AccountOwnershipResolution), decision.PublicId,
                null, new { ObservationId = observation.PublicId, PersonId = person.PublicId, ActorId = actor.PublicId,
                    decision.DecidedAt, decision.DependencyRevision }, decision.Reason,
                new OperationReasonContext("HumanCaptured", "Human", actor.PublicId, "Human", actor.PublicId, null, true), ct,
                message: "Se registró una resolución de ambigüedad. Requiere una nueva ejecución; no se modificó el resultado histórico ni se crearon accesos.");
            return new AccountOwnershipResolutionView(decision.PublicId, person.PublicId, actor.PublicId, actor.Username,
                decision.DecidedAt, decision.Reason, decision.DependencyRevision, $"{person.FirstName} {person.LastName}".Trim());
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<IReadOnlyList<AccountOwnershipResolutionView>> ReadResolutionHistoryAsync(AccountDiscoveryExecution execution,
        AccountDiscoveryObservation observation, CancellationToken ct)
        => await (from decision in db.AccountOwnershipResolutions.AsNoTracking()
            join previous in db.AccountDiscoveryObservations.AsNoTracking() on decision.AccountDiscoveryObservationId equals previous.Id
            join origin in db.AccountDiscoveryExecutions.AsNoTracking() on previous.AccountDiscoveryExecutionId equals origin.Id
            join person in db.Persons.IgnoreQueryFilters().AsNoTracking() on decision.PersonId equals person.Id
            join actor in db.SysUsers.IgnoreQueryFilters().AsNoTracking() on decision.DecidedBySysUserId equals actor.Id
            where origin.ConnectorId == execution.ConnectorId && origin.ExternalScope == execution.ExternalScope
                && origin.ExternalAccountIdType == execution.ExternalAccountIdType && previous.ExternalAccountId == observation.ExternalAccountId
            orderby decision.Id descending
            select new AccountOwnershipResolutionView(decision.PublicId, person.PublicId, actor.PublicId, actor.Username,
                decision.DecidedAt, decision.Reason, decision.DependencyRevision,
                (person.FirstName + " " + person.LastName).Trim())).ToArrayAsync(ct);

    private static async IAsyncEnumerable<EnumeratedAccountIdentity> SingleIdentity(EnumeratedAccountIdentity identity)
    { yield return identity; await Task.CompletedTask; }
}
