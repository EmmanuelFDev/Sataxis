using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.AccountDiscovery;

public sealed partial class AccountDiscoveryService
{
    private const string OwnershipVariant = "DiscoveredAccountOwnership";
    private const string PendingOwnership = "PendingOwnershipApproval";

    private async Task PrepareOwnershipApprovalAsync(Plan plan, AccountDiscoveryObservation observation, AccountDiscoveryMatch match,
        Account account, AccountTechnicalConnection link, Person person, CancellationToken ct)
    {
        var tasks = modelTasks ?? throw new AccountNamePolicyException("No está disponible el servicio de propuestas para aceptar la titularidad descubierta.");
        observation.Status = PendingOwnership;
        observation.Message = "Esta ejecución registró una propuesta de titularidad pendiente de aprobación y aplicación en Gobierno de cambios. No incorporó la Cuenta ni modificó su titular.";
        await db.SaveChangesAsync(ct);
        var source = plan.Source ?? throw new AccountNamePolicyException("La propuesta no conserva el origen de identificación verificado.");
        var context = new DiscoveredOwnershipContext(plan.Execution.Id, plan.Execution.PublicId, plan.Execution.ConnectorId,
            plan.Policy, plan.Inputs.ToArray(), plan.SelectedPeople.Order().ToArray(), plan.ApplicationIds.Order().ToArray(),
            plan.Execution.SourceRevision, plan.Execution.ExternalScope, plan.Execution.ExternalAccountIdType, match, plan.ResolutionCutoff,
            source.Connector.TechnicalConnectionId, source.Connector.TechnicalConnection.TechnicalPlatformId,
            source.Connector.TechnicalConnection.Type);
        var before = await ReadOwnershipProposalAsync(context, observation.Id, account.Id, link.Id, person.Id, ct);
        var after = before with { PersonId = person.PublicId };
        var operationReason = await ResolveOwnershipReasonAsync(observation, account, person, ct);
        var response = await tasks.PrepareEntityAsync(new(nameof(Account), account.Id, ExecutionQueueTypes.AccessModelReconciliation,
            ExecutionOperationTypes.UpdateAttributes, $"Aceptar titularidad descubierta de {account.Username}",
            operationReason.Reason,
            JsonSerializer.Serialize(before), JsonSerializer.Serialize(after), [person.Id], OperationVariant: OwnershipVariant,
            BaseRowVersion: before.AccountRowVersion, InternalOperationReasonContext: operationReason.Context), ct);
        if ((int)response.Status >= 400 || response.Value is not AccessChangeTaskDto task)
            throw new AccountNamePolicyException("No se pudo registrar la propuesta de titularidad descubierta.");
        var saved = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
            .Where(item => item.PublicId == task.Id).Select(item => item.PayloadJson).SingleAsync(ct);
        var taskReason = OperationReasonContinuation.FromPayload(saved, task.Id)
            ?? throw new InvalidOperationException("La propuesta de titularidad no conserva la procedencia de Motivo.");
        await audit.WriteOperationChangeAsync("RequestDiscoveredAccountOwnership", nameof(Account), account.PublicId,
            before, after, new { TaskId = task.Id }, taskReason.Reason, taskReason.Context, ct,
            message: "Se solicitó aceptar la titularidad descubierta. La Cuenta y la evidencia histórica conservan su estado efectivo.");
    }

    private async Task<OperationReasonContinuation> ResolveOwnershipReasonAsync(AccountDiscoveryObservation observation,
        Account account, Person person, CancellationToken ct)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(db,
            [new(nameof(Account), ExecutionOperationTypes.UpdateAttributes)], false, ct);
        var required = requirements.EffectiveMode == OperationReasonMode.Required;
        if (observation.AccountOwnershipResolutionId is long decisionId)
        {
            var decision = await (from resolution in db.AccountOwnershipResolutions.AsNoTracking()
                join actor in db.SysUsers.AsNoTracking() on resolution.DecidedBySysUserId equals actor.Id
                where resolution.Id == decisionId && resolution.PersonId == person.Id
                    && resolution.DependencyRevision == observation.DependencyRevision
                select new { resolution.Reason, ActorId = actor.PublicId }).SingleAsync(ct);
            return new(decision.Reason, new("HumanReused", "Human", decision.ActorId,
                "Human", decision.ActorId, null, required));
        }
        return new("SATAxis identificó la titularidad mediante la política de descubrimiento y la evidencia vigente del Conector.",
            new("SystemGenerated", "System", null, "System", null, null, required));
    }

    public async Task ApplyOwnershipAsync(long taskId, CancellationToken cancellationToken = default)
    {
        var approval = await ReadOwnershipApprovalAsync(taskId, cancellationToken);
        if (approval.Snapshot.AppliedAt.HasValue) return;
        await ModelChangeApprovalGate.RequireAsync(db, taskId, cancellationToken);
        var context = approval.Before.Context;
        // La lectura externa se realiza antes de abrir la transacción de negocio.
        var source = await sources.LoadAsync(context.ConnectorId, cancellationToken);
        if (source.Connector.TechnicalConnectionId != context.TechnicalConnectionId
            || source.Connector.TechnicalConnection.TechnicalPlatformId != context.TechnicalPlatformId
            || source.Connector.TechnicalConnection.Type != context.ConnectionType
            || source.Identification.ExternalAccountIdType != context.ExternalAccountIdType)
            throw new AccountNamePolicyException("Cambió la Conexión, Plataforma o tipo de identidad de la titularidad aprobada. Revise una propuesta nueva.");
        var sourceChanged = source.Revision != context.SourceRevision;
        if (sourceChanged && AccountIdentityContinuity.ObjectProofRevision(
                context.Match.Identity.ContinuityEvidenceJson, context.ExternalAccountIdType) is null)
            throw new AccountNamePolicyException("El origen fue corregido, pero la propuesta no conserva una prueba de continuidad del objeto externo. Se necesita una lectura nueva para comprobar su identidad.");
        // El verificador compara también la prueba anterior con el repositorio/objeto
        // observado ahora. Corregir IP o puerto no sustituye la Cuenta aprobada.
        if (!await sources.VerifyAsync(source, context.Match.Identity, cancellationToken))
            throw new AccountNamePolicyException("No se pudo confirmar la misma Cuenta externa de la propuesta. Corrija la conexión y reintente; si cambió su identidad, revise un descubrimiento nuevo.");

        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            approval = await ReadOwnershipApprovalAsync(taskId, ct);
            if (approval.Snapshot.AppliedAt.HasValue) return;
            await ModelChangeApprovalGate.RequireAsync(db, taskId, ct);
            var current = await ReadOwnershipProposalAsync(context, approval.Before.ObservationId, approval.Before.AccountId,
                approval.Before.ConnectionId, approval.Before.TargetPersonInternalId, ct);
            if (!SameOwnershipJson(JsonSerializer.Serialize(current), JsonSerializer.Serialize(approval.Before)))
                throw new AccountNamePolicyException("La Cuenta, la Identidad o la observación cambió después de solicitar la titularidad. Debe revisar una propuesta nueva.");
            var execution = await db.AccountDiscoveryExecutions.AsNoTracking().SingleAsync(x => x.Id == context.ExecutionId && !x.IsDeleted, ct);
            if (execution.PublicId != context.ExecutionPublicId || execution.ConnectorId != context.ConnectorId
                || execution.SourceRevision != context.SourceRevision || execution.ExternalScope != context.ExternalScope
                || execution.ExternalAccountIdType != context.ExternalAccountIdType
                || !SameOwnershipJson(execution.PolicySnapshotJson, JsonSerializer.Serialize(context.Policy))
                || !SameOwnershipJson(execution.PersonInputsJson, JsonSerializer.Serialize(context.Inputs))
                || !Deserialize<Guid[]>(execution.ApplicationIdsJson).Order().SequenceEqual(context.ApplicationIds))
                throw new AccountNamePolicyException("La ejecución ya no conserva la política, entradas y destinos que originaron la propuesta.");
            var observation = await db.AccountDiscoveryObservations.AsNoTracking().SingleAsync(x => x.Id == approval.Before.ObservationId, ct);
            var plan = new Plan(execution, context.Policy, context.Inputs, context.SelectedPeople.ToHashSet(), context.ApplicationIds,
                source, context.ResolutionCutoff);
            if (!await ApplyObservationAsync(plan, observation, context.Match, ct, null, taskId, externalVerified: true,
                    verifiedSource: source))
                throw new AccountNamePolicyException("Las dependencias de la titularidad ya no permiten aplicar la propuesta. Inicie un descubrimiento nuevo.");
            var accountOwner = await db.Accounts.AsNoTracking().Where(x => x.Id == approval.Before.AccountId).Select(x => x.PersonId).SingleAsync(ct);
            if (accountOwner != approval.Before.TargetPersonInternalId)
                throw new AccountNamePolicyException("La titularidad aplicada no coincide con la aprobada.");
            approval.Snapshot.AppliedAt = DateTimeOffset.UtcNow;
            approval.Snapshot.EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(approval.Snapshot.AfterJson);
            if (sourceChanged)
                await audit.WriteAsync("RevalidateDiscoveredOwnershipSource", nameof(Account), approval.Before.Id,
                    new { context.SourceRevision, context.ExternalScope },
                    new { SourceRevision = source.Revision, source.Identification.ExternalAccountScope,
                        ExecutionId = context.ExecutionPublicId, TaskId = approval.TaskPublicId }, cancellationToken: ct,
                    message: "Se confirmó la misma identidad externa con la configuración corregida, conservando la propuesta, sus aprobaciones y la evidencia histórica.");
            await db.SaveChangesAsync(ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<DiscoveredOwnershipApproval> ReadOwnershipApprovalAsync(long taskId, CancellationToken ct)
    {
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
        using var payload = JsonDocument.Parse(task.PayloadJson);
        if (task.EntityType != nameof(Account) || !task.EntityId.HasValue || task.OperationType != ExecutionOperationTypes.UpdateAttributes
            || task.JobType != ExecutionQueueTypes.AccessModelReconciliation || task.Status != ExecutionQueueStatuses.Running
            || payload.RootElement.GetProperty("operationVariant").GetString() != OwnershipVariant)
            throw new AccountNamePolicyException("La tarea no autoriza aceptar esta titularidad descubierta.");
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
        await db.Entry(snapshot).ReloadAsync(ct);
        var before = Deserialize<DiscoveredOwnershipProposal>(snapshot.BeforeJson);
        var after = Deserialize<DiscoveredOwnershipProposal>(snapshot.AfterJson);
        if (snapshot.EntityType != nameof(Account) || snapshot.EntityId != task.EntityId || before.AccountId != task.EntityId || before.PersonId.HasValue
            || after.PersonId != before.TargetPersonId
            || !SameOwnershipJson(snapshot.AfterJson, JsonSerializer.Serialize(before with { PersonId = before.TargetPersonId }))
            || !SameOwnershipJson(snapshot.BeforeJson, payload.RootElement.GetProperty("beforeJson").GetString()!)
            || !SameOwnershipJson(snapshot.AfterJson, payload.RootElement.GetProperty("afterJson").GetString()!)
            || payload.RootElement.GetProperty("baseRowVersion").GetString() != before.AccountRowVersion
            || !before.Context.SelectedPeople.Contains(before.TargetPersonId))
            throw new AccountNamePolicyException("La fotografía de titularidad no coincide con la propuesta aprobada.");
        ModelChangeOperations.RequireCoverage(payload.RootElement, [ExecutionOperationTypes.UpdateAttributes], task.OperationType);
        return new(snapshot, before, task.PublicId);
    }

    private async Task<DiscoveredOwnershipProposal> ReadOwnershipProposalAsync(DiscoveredOwnershipContext context, long observationId,
        long accountId, long connectionId, long personId, CancellationToken ct)
    {
        var account = await db.Accounts.AsNoTracking().SingleAsync(x => x.Id == accountId && !x.IsDeleted, ct);
        var link = await db.AccountTechnicalConnections.AsNoTracking().SingleAsync(x => x.Id == connectionId && !x.IsDeleted && x.AccountId == accountId, ct);
        var person = await db.Persons.AsNoTracking().SingleAsync(x => x.Id == personId && !x.IsDeleted, ct);
        var observation = await db.AccountDiscoveryObservations.AsNoTracking().SingleAsync(x => x.Id == observationId && !x.IsDeleted, ct);
        var currentOwner = account.PersonId.HasValue ? await db.Persons.AsNoTracking().Where(x => x.Id == account.PersonId)
            .Select(x => (Guid?)x.PublicId).SingleAsync(ct) : null;
        if (observation.Status != PendingOwnership || observation.AccountId.HasValue || observation.PersonId.HasValue
            || observation.AccountDiscoveryExecutionId != context.ExecutionId || link.ConnectorId != context.ConnectorId
            || link.TechnicalConnectionId != context.TechnicalConnectionId || account.TechnicalPlatformId != context.TechnicalPlatformId
            || observation.ExternalAccountId != context.Match.Identity.ExternalId || observation.AccountName != context.Match.Identity.Name
            || !Deserialize<Guid[]>(observation.CandidatePersonIdsJson).ToHashSet().SetEquals(context.Match.CandidatePersonIds))
            throw new AccountNamePolicyException("La observación no conserva la identidad y el alcance pendientes de aceptación.");
        return new(account.Id, account.PublicId, account.Username, currentOwner, Convert.ToBase64String(account.RowVersion), account.IdentityRevision,
            link.Id, Convert.ToBase64String(link.RowVersion), person.Id, person.PublicId, Convert.ToBase64String(person.RowVersion),
            observation.Id, observation.PublicId, Convert.ToBase64String(observation.RowVersion), observation.DependencyRevision,
            observation.AccountOwnershipResolutionId, context);
    }

    private static bool SameOwnershipJson(string left, string right)
        => ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(left) == ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(right);

    private sealed record DiscoveredOwnershipApproval(AccessChangeEntitySnapshot Snapshot, DiscoveredOwnershipProposal Before, Guid TaskPublicId);
    private sealed record DiscoveredOwnershipProposal(long AccountId, Guid Id, string Username, Guid? PersonId, string AccountRowVersion,
        Guid IdentityRevision, long ConnectionId, string ConnectionRowVersion, long TargetPersonInternalId, Guid TargetPersonId,
        string TargetPersonRowVersion, long ObservationId, Guid ObservationPublicId, string ObservationRowVersion, string DependencyRevision,
        long? ResolutionId, DiscoveredOwnershipContext Context);
    private sealed record DiscoveredOwnershipContext(long ExecutionId, Guid ExecutionPublicId, long ConnectorId, AccountPolicyView Policy,
        AccountDiscoveryPersonInput[] Inputs, Guid[] SelectedPeople, Guid[] ApplicationIds, string SourceRevision, string ExternalScope,
        string ExternalAccountIdType, AccountDiscoveryMatch Match, DateTimeOffset? ResolutionCutoff,
        long TechnicalConnectionId, long TechnicalPlatformId, string ConnectionType);
}
