using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccountIdentityApplicationService(
    SataxisDbContext db, IAuditWriter audit, IAccessChangeTaskApplicationService tasks) : IAccountIdentityApplicationService
{
    internal const string OperationVariant = "AccountOwnershipChange";

    public Task<OperationResult<Account>> LinkPersonAsync(Guid accountId, Guid personId, CancellationToken cancellationToken = default,
        byte[]? expectedRowVersion = null, string? operationReason = null)
        => ChangePersonAsync(accountId, personId, expectedRowVersion, operationReason, cancellationToken);

    public Task<OperationResult<Account>> UnlinkPersonAsync(Guid accountId, CancellationToken cancellationToken = default,
        byte[]? expectedRowVersion = null, string? operationReason = null)
        => ChangePersonAsync(accountId, null, expectedRowVersion, operationReason, cancellationToken);

    private Task<OperationResult<Account>> ChangePersonAsync(Guid accountId, Guid? personId, byte[]? expectedRowVersion,
        string? operationReason, CancellationToken cancellationToken)
        => SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == accountId, ct);
            if (account is null) return OperationResult<Account>.NotFound("Cuenta no encontrada.");
            if (expectedRowVersion is not null && !account.RowVersion.AsSpan().SequenceEqual(expectedRowVersion))
                return OperationResult<Account>.Conflict("La Cuenta cambió desde su lectura. Recargue los datos antes de solicitar la titularidad.");
            var target = personId.HasValue ? await db.Persons.SingleOrDefaultAsync(x => x.PublicId == personId, ct) : null;
            if (personId.HasValue && target is null)
                return OperationResult<Account>.Validation("La Identidad no existe o fue eliminada.");
            if (account.PersonId == target?.Id) return OperationResult<Account>.Success(account);
            var before = await ReadSnapshotAsync(account.Id, target?.Id, ct);
            var after = before with { PersonId = target?.PublicId, IsMainAccount = false };
            var pending = await PendingAccountTasks(account.Id).OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
            if (pending is not null)
            {
                using var payload = JsonDocument.Parse(pending.PayloadJson);
                var sameRequest = payload.RootElement.TryGetProperty("operationVariant", out var variant)
                    && variant.GetString() == OperationVariant
                    && payload.RootElement.TryGetProperty("beforeJson", out var original)
                    && payload.RootElement.TryGetProperty("afterJson", out var proposed)
                    && SameJson(original.GetString()!, JsonSerializer.Serialize(before))
                    && SameJson(proposed.GetString()!, JsonSerializer.Serialize(after));
                return sameRequest ? OperationResult<Account>.Success(account)
                    : OperationResult<Account>.Conflict("La Cuenta tiene otra propuesta pendiente o cambió desde que se solicitó su titularidad.");
            }
            if (await HasOwnershipDependenciesAsync(account.Id, ct) || await HasPendingCreationAsync(before, ct))
                return OperationResult<Account>.Conflict("La Cuenta conserva receptores, asignaciones, historia o trabajo pendiente. No se puede transferir ni desvincular su titularidad desde esta operación.");
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(db,
                OwnershipOperations(before).Select(operation => new ModelChangePolicyScope(nameof(Account), operation)).ToArray(), false, ct);
            string? reason;
            try { reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode); }
            catch (System.ComponentModel.DataAnnotations.ValidationException error) { return OperationResult<Account>.Validation(error.Message); }
            var response = await tasks.PrepareEntityAsync(new(nameof(Account), account.Id, ExecutionQueueTypes.AccessModelReconciliation,
                ExecutionOperationTypes.UpdateOwnership, $"Reevaluar titularidad de la Cuenta '{account.Username}'",
                reason ?? string.Empty,
                JsonSerializer.Serialize(before), JsonSerializer.Serialize(after), AffectedPeople(before), OperationVariant: OperationVariant,
                BaseRowVersion: before.RowVersion, OperationTypes: OwnershipOperations(before)), ct);
            if (response.Status is not (UseCaseHttpStatus.Created or UseCaseHttpStatus.Ok))
                throw new InvalidOperationException("No se pudo registrar la solicitud de cambio de titularidad.");
            await audit.WriteCapturedOperationReasonAsync(personId.HasValue ? "RequestLinkAccountPerson" : "RequestUnlinkAccountPerson",
                nameof(Account), account.PublicId, before, after, justification: reason ?? string.Empty,
                required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct,
                message: "Se registró la propuesta de titularidad. La Cuenta conserva su titular vigente hasta su aplicación autorizada.");
            return OperationResult<Account>.Success(account);
        }, cancellationToken, IsolationLevel.Serializable);

    public Task<OperationResult<Account>> ApplyPersonChangeByInternalIdAsync(long internalAccountId, string afterJson,
        long executionQueueItemId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == executionQueueItemId && !x.IsDeleted, ct);
            if (task is null || task.EntityType != nameof(Account) || task.EntityId != internalAccountId
                || task.JobType != ExecutionQueueTypes.AccessModelReconciliation || task.OperationType != ExecutionOperationTypes.UpdateOwnership
                || task.Status != ExecutionQueueStatuses.Running)
                return OperationResult<Account>.Conflict("La tarea no autoriza aplicar el cambio de titularidad de esta Cuenta.");
            var snapshot = await db.AccessChangeEntitySnapshots.SingleOrDefaultAsync(x => x.ExecutionQueueItemId == task.Id, ct);
            if (snapshot is null) return OperationResult<Account>.Conflict("La tarea no conserva su fotografía de titularidad.");
            await db.Entry(snapshot).ReloadAsync(ct);
            using var payload = JsonDocument.Parse(task.PayloadJson);
            if (payload.RootElement.GetProperty("operationVariant").GetString() != OperationVariant
                || snapshot.EntityType != nameof(Account) || snapshot.EntityId != internalAccountId
                || !SameJson(snapshot.BeforeJson, payload.RootElement.GetProperty("beforeJson").GetString()!)
                || !SameJson(snapshot.AfterJson, payload.RootElement.GetProperty("afterJson").GetString()!)
                || !SameJson(afterJson, snapshot.AfterJson))
                return OperationResult<Account>.Conflict("La fotografía no coincide con la propuesta aprobada de titularidad.");
            var before = ReadSnapshot(snapshot.BeforeJson); var after = ReadSnapshot(snapshot.AfterJson);
            if (before.PersonId == after.PersonId || after.PersonId != before.TargetPerson?.Id
                || !SameJson(snapshot.AfterJson, JsonSerializer.Serialize(before with { PersonId = before.TargetPerson?.Id, IsMainAccount = false }))
                || payload.RootElement.GetProperty("baseRowVersion").GetString() != before.RowVersion
                || !payload.RootElement.GetProperty("personIds").EnumerateArray().Select(x => x.GetInt64()).Order().SequenceEqual(AffectedPeople(before)))
                return OperationResult<Account>.Conflict("La propuesta contiene cambios ajenos a la titularidad autorizada.");
            ModelChangeOperations.RequireCoverage(payload.RootElement, OwnershipOperations(before), task.OperationType);
            await ModelChangeApprovalGate.RequireAsync(db, task.Id, ct);
            var account = await db.Accounts.SingleOrDefaultAsync(x => x.Id == internalAccountId, ct);
            if (account is null) return OperationResult<Account>.NotFound("No se encontró la Cuenta de la propuesta.");
            if (snapshot.AppliedAt.HasValue) return OperationResult<Account>.Success(account);
            var current = await ReadSnapshotAsync(account.Id, before.TargetPerson?.InternalId, ct);
            if (!SameJson(JsonSerializer.Serialize(current), snapshot.BeforeJson))
                return OperationResult<Account>.Conflict("La Cuenta, sus Conectores o las Identidades cambiaron desde la solicitud. Revise una propuesta nueva.");
            if (await HasOwnershipDependenciesAsync(account.Id, ct, task.Id) || await HasPendingCreationAsync(before, ct))
                return OperationResult<Account>.Conflict("La Cuenta adquirió historia, receptores, asignaciones o trabajo incompatible con el cambio de titularidad.");
            account.PersonId = before.TargetPerson?.InternalId;
            account.IsMainAccount = false;
            await db.SaveChangesAsync(ct);
            var reasonContext = OperationReasonContextStorage.ReadReused(task.PayloadJson, task.PublicId)
                ?? throw new InvalidOperationException("La tarea de titularidad no conserva la procedencia del Motivo.");
            await audit.WriteOperationReasonAsync(after.PersonId.HasValue ? "ApplyLinkAccountPerson" : "ApplyUnlinkAccountPerson",
                nameof(Account), account.PublicId, before, after,
                payload.RootElement.GetProperty("reason").GetString() ?? string.Empty, reasonContext, cancellationToken: ct,
                message: "Se aplicó la titularidad aprobada conservando el alcance de Conectores y la historia de la Cuenta.");
            snapshot.AppliedAt = DateTimeOffset.UtcNow;
            snapshot.EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(snapshot.AfterJson);
            await db.SaveChangesAsync(ct);
            await FormalCatalogNotice.CaptureAsync(db, account, OwnershipOperations(before), [], ct, executionQueueItemId);
            return OperationResult<Account>.Success(account);
        }, cancellationToken, IsolationLevel.Serializable);

    private static IReadOnlyList<string> OwnershipOperations(OwnershipSnapshot before) => before.IsMainAccount
        ? [ExecutionOperationTypes.UpdateOwnership, ExecutionOperationTypes.UpdateMainAccount]
        : [ExecutionOperationTypes.UpdateOwnership];

    private IQueryable<ExecutionQueueItem> PendingAccountTasks(long accountId)
        => ExecutionQueueDependencyQuery.ReadCommitted(db).BlockingModelOperations().IgnoreQueryFilters().AsNoTracking().Where(x => !x.IsDeleted
            && x.EntityType == nameof(Account) && x.EntityId == accountId && PendingStatuses.Contains(x.Status));

    private async Task<bool> HasOwnershipDependenciesAsync(long accountId, CancellationToken ct, long? ignoredTaskId = null)
    {
        if (await db.AccountDiscoveryObservations.IgnoreQueryFilters().AnyAsync(x => x.AccountId == accountId, ct)
            || await (from recipient in db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
                join connection in db.AccountTechnicalConnections.IgnoreQueryFilters() on recipient.AccountTechnicalConnectionId equals connection.Id
                where connection.AccountId == accountId select recipient.Id).AnyAsync(ct)
            || await db.AccountTechnicalRoleAssignments.IgnoreQueryFilters().AnyAsync(x => x.AccountId == accountId, ct)
            || await db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters().AnyAsync(x => x.AccountId == accountId, ct)
            || await db.AccessRemediationTasks.IgnoreQueryFilters().AnyAsync(x => x.AccountId == accountId, ct)) return true;
        var connectionIds = db.AccountTechnicalConnections.IgnoreQueryFilters().Where(x => x.AccountId == accountId).Select(x => x.Id);
        return await ExecutionQueueDependencyQuery.ReadCommitted(db).BlockingModelOperations().IgnoreQueryFilters().AsNoTracking().AnyAsync(x => !x.IsDeleted
            && x.Id != ignoredTaskId && (x.EntityType == nameof(Account) && x.EntityId == accountId
                || x.EntityType == nameof(AccountTechnicalConnection) && connectionIds.Contains(x.EntityId!.Value))
            && PendingStatuses.Contains(x.Status), ct);
    }

    private Task<bool> HasPendingCreationAsync(OwnershipSnapshot snapshot, CancellationToken ct)
    {
        var people = AffectedPeople(snapshot);
        return ExecutionQueueDependencyQuery.ReadCommitted(db).BlockingModelOperations().AsNoTracking().AnyAsync(x => x.EntityType == nameof(Person)
            && people.Contains(x.EntityId!.Value)
            && (x.OperationType == ExecutionOperationTypes.Create || x.OperationType == ExecutionOperationTypes.UpdateConnectors)
            && PendingStatuses.Contains(x.Status), ct);
    }

    private static readonly string[] PendingStatuses = [ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Scheduled,
        ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Running, ExecutionQueueStatuses.Failed];
}
