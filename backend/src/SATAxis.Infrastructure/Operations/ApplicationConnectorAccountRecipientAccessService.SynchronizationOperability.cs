using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private sealed record SafeSynchronizationRecovery(ExecutionQueueItem Model, ExecutionQueueItem[] Evidence);

    public Task<IReadOnlyList<Guid>> GetSynchronizationRecoveryOriginsByInternalIdAsync(long internalPersonId,
        IReadOnlyList<AccountAccessSynchronizationTarget> targets, CancellationToken ct = default)
        => SataxisEfTransaction.ExecuteAsync<IReadOnlyList<Guid>>(_db, async token =>
            (await ReadSafeSynchronizationRecoveryAsync(internalPersonId, targets, token)).Select(x => x.Model.PublicId).Distinct().ToArray(),
            ct, IsolationLevel.Serializable);

    public Task RecoverSynchronizationOperabilityByInternalIdAsync(long internalPersonId,
        IReadOnlyList<AccountAccessSynchronizationTarget> targets, long internalRequestId,
        IReadOnlyList<Guid> expectedOrigins, CancellationToken ct = default)
        => SataxisEfTransaction.ExecuteAsync(_db,
            token => RecoverSynchronizationOperabilityCoreAsync(internalPersonId, targets, internalRequestId, expectedOrigins, token),
            ct, IsolationLevel.Serializable);

    private async Task RecoverSynchronizationOperabilityCoreAsync(long internalPersonId,
        IReadOnlyList<AccountAccessSynchronizationTarget> targets, long internalRequestId,
        IReadOnlyList<Guid> expectedOrigins, CancellationToken ct)
    {
        if (expectedOrigins.Count == 0) return;
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
        var request = await _db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == internalRequestId && !x.IsDeleted, ct);
        var requestedTargets = ReadSynchronizationTargetsForRecovery(request, internalPersonId);
        if (requestedTargets is null || targets.Any(x => !requestedTargets.Contains(x))
            || request.Status is ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)
            throw new InvalidOperationException("La solicitud no autoriza recuperar estos destinos de sincronización.");
        var safe = await ReadSafeSynchronizationRecoveryAsync(internalPersonId, targets, ct);
        var allowed = safe.ToDictionary(x => x.Model.PublicId);
        var actor = await SynchronizationRecoveryActorAsync(request, ct);
        foreach (var id in expectedOrigins.Distinct())
        {
            var model = await _db.ExecutionQueueItems.SingleAsync(x => x.PublicId == id && !x.IsDeleted, ct);
            await _db.Entry(model).ReloadAsync(ct);
            if (OperationalRecoveryMetadata.IsRecovered(model.ResultJson, model.PublicId)) continue;
            if (!allowed.TryGetValue(id, out var proof))
                throw new InvalidOperationException("Cambió la evidencia de la sincronización anterior. No se liberó su bloqueo.");
            var reason = $"Recuperación automática por la sincronización {request.PublicId}: paquete terminado sin modificaciones externas.";
            var decision = new OperationalRecoveryInfo(OperationalRecoveryMetadata.CurrentVersion, model.PublicId,
                actor, DateTimeOffset.UtcNow, reason, model.Status, true);
            model.ResultJson = OperationalRecoveryMetadata.Record(model.ResultJson, decision);
            model.WaitingReasonCode = OperationalRecoveryMetadata.WaitingReasonCode;
            model.LastProgressAt = decision.RecoveredAt;
            var resources = await _db.ExecutionQueueItemResources.IgnoreQueryFilters().Where(x => !x.IsDeleted
                && x.ExecutionQueueItemId == model.Id).ToArrayAsync(ct);
            foreach (var resource in resources.Where(x => x.ResourceKey.StartsWith("model-entity:", StringComparison.Ordinal)
                || x.ResourceKey.StartsWith("person-access:", StringComparison.Ordinal)
                || x.ResourceKey.StartsWith("application-connector-links:", StringComparison.Ordinal)))
                resource.IsDeleted = true;
            await _audit.WriteAsync("SynchronizationOperabilityRecoveredAutomatically", nameof(ExecutionQueueItem), model.PublicId,
                newValues: new
                {
                    Recovery = decision, RequestId = request.PublicId, Automatic = true,
                    Evidence = proof.Evidence.Select(x => new { x.PublicId, x.Status, x.Attempts,
                        Version = Convert.ToBase64String(x.RowVersion) }).ToArray()
                }, justification: reason, cancellationToken: ct,
                message: "Se recuperó automáticamente la operabilidad de una sincronización sin modificaciones externas. Se conservó su resultado histórico.");
        }
        await _db.SaveChangesAsync(ct);
    }

    private async Task<SafeSynchronizationRecovery[]> ReadSafeSynchronizationRecoveryAsync(long personId,
        IReadOnlyList<AccountAccessSynchronizationTarget> targets, CancellationToken ct)
    {
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
        var candidates = await ReadSynchronizationRecoveryTargetsAsync(personId, targets, ct);
        if (candidates.Length == 0) return [];
        var current = new List<SynchronizationRecoveryTarget>();
        foreach (var candidate in candidates)
        {
            var registration = await ReadLogicalAccountRegistrationAsync(candidate.RegistrationId, ct);
            var cause = FormalLogicalAccountCause.Read(registration);
            var origin = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [registration.ParentExecutionQueueItemId!.Value])
                .AsNoTracking().SingleAsync(x => !x.IsDeleted, ct);
            if ((await cause.ReadEffectiveScopeAsync(_db, origin, candidate.Target.AccountId, ct)).HasTechnicalTargets
                && await SynchronizationRecoveryCandidateErrorAsync(cause, candidate.Target.AccountId, ct) is null)
                current.Add(candidate);
        }
        if (current.Count == 0) return [];
        var result = new Dictionary<Guid, SafeSynchronizationRecovery>();
        var accountIds = current.Select(x => x.Target.AccountId).Distinct().ToArray();
        var personHistory = await ExecutionQueueDependencyQuery.ReadCommittedForEntity(_db, nameof(Person), personId).AsNoTracking()
            .IgnoreQueryFilters().Where(x => !x.IsDeleted && (x.RequestSource == ExplicitSynchronizationSource
                || x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle && x.OperationType == ExecutionOperationTypes.SynchronizeAccess))
            .ToArrayAsync(ct);
        var accountHistory = await ExecutionQueueDependencyQuery.ReadCommittedForEntities(_db, nameof(Account), accountIds).AsNoTracking()
            .IgnoreQueryFilters().Where(x => !x.IsDeleted && x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
                && x.OperationType == ExecutionOperationTypes.SynchronizeAccess).ToArrayAsync(ct);
        var roots = personHistory.Concat(accountHistory).Where(x => HasTerminalSynchronizationLease(x)
            && (x.RequestSource == ExplicitSynchronizationSource && x.JobType == ExecutionQueueTypes.AccessModelReconciliation
                || x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle && x.OperationType == ExecutionOperationTypes.SynchronizeAccess))
            .ToArray();
        var checkedPackets = new HashSet<long>();
        foreach (var root in roots)
        {
            if (OperationalRecoveryMetadata.IsRecovered(root.ResultJson, root.PublicId)) continue;
            var scope = ReadSynchronizationTargetsForRecovery(root, personId);
            if (scope is null || scope.Count == 0) continue;
            var top = root;
            // La liberación del origen técnico incluye su solicitud manual, nunca
            // una operación de traslado, edición o composición que ya modificó el modelo.
            if (root.ParentExecutionQueueItemId is long parentId)
            {
                var parent = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [parentId]).AsNoTracking()
                    .SingleOrDefaultAsync(x => x.Id == parentId && !x.IsDeleted, ct);
                if (parent is not null && ManualBusinessActionService.ReadSynchronizationRecoveryTargets(parent, personId) is not null)
                    top = parent;
            }
            if (!HasTerminalSynchronizationLease(top)) continue;
            if (!checkedPackets.Add(top.Id)) continue;
            var preliminary = await ReadSynchronizationPacketAsync(top.Id, ct, lockRows: false);
            if (preliminary.Length == 0 || preliminary.Any(x => !HasTerminalSynchronizationLease(x))) continue;
            var proof = await ReadSynchronizationPacketAsync(top.Id, ct);
            if (proof.Length == 0 || !proof.Any(x => x.Status == ExecutionQueueStatuses.Failed)
                || proof.Any(x => !HasTerminalSynchronizationLease(x))) continue;
            var taskIds = proof.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId.HasValue)
                .Select(x => x.EntityId!.Value).Distinct().ToArray();
            var tasks = await _db.AccessRemediationTasks.IgnoreQueryFilters().Where(x => taskIds.Contains(x.Id)).ToArrayAsync(ct);
            if (tasks.Any(x => x.PersonId != personId || x.Status is not (AccessRemediationStatuses.Verified
                or AccessRemediationStatuses.Failed or AccessRemediationStatuses.Cancelled or AccessRemediationStatuses.Rejected))) continue;
            var accepted = true;
            var models = new List<ExecutionQueueItem>();
            foreach (var row in proof)
            {
                if (ReadSynchronizationTargetsForRecovery(row, personId) is not null) { models.Add(row); continue; }
                if (row.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement
                    && row.RequestSource == SynchronizationAccountRecoverySource) continue;
                if (row.JobType == ExecutionQueueTypes.AccessModelReconciliation
                    && await IsUnappliedAccountPreparationAsync(row, personId, ct)) { models.Add(row); continue; }
                if (row.JobType is not (ExecutionQueueTypes.AccessRemediationExecution or ExecutionQueueTypes.AccessRemediationObservation)
                    || tasks.All(x => x.Id != row.EntityId) || !HasNoExternalSynchronizationMutation(row))
                { accepted = false; break; }
            }
            if (!accepted) continue;
            var runs = await _db.AutomatedRemediationRuns.AsNoTracking().Where(x => taskIds.Contains(x.AccessRemediationTaskId))
                .Select(x => new { x.ResultJson, x.IsDryRun, x.Operation, x.Status }).ToArrayAsync(ct);
            if (runs.Any(run => AccessRemediationExecutionPolicy.HasPossibleExternalMutation(1, run.ResultJson)
                || !run.IsDryRun && run.Status == AccessRemediationStatuses.Verified
                    && (run.Operation is TechnicalPermissionOperationTypes.Grant or TechnicalPermissionOperationTypes.Revoke or TechnicalPermissionOperationTypes.Rollback))) continue;
            // Una evidencia de escritura exige la revisión operativa existente;
            // una consulta posterior no borra ni sustituye ese antecedente.
            var workIds = proof.Select(x => x.Id).ToArray();
            if (await _db.PlatformAccessChangeEvidence.IgnoreQueryFilters().AnyAsync(x =>
                (x.AccessRemediationTaskId.HasValue && taskIds.Contains(x.AccessRemediationTaskId.Value)
                    || x.ExecutionQueueItemId.HasValue && workIds.Contains(x.ExecutionQueueItemId.Value))
                && x.Operation != TechnicalPermissionOperationTypes.Query, ct)) continue;
            foreach (var model in models.Where(x => !x.IsDeleted
                && (x.Status is ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed)))
                if (!OperationalRecoveryMetadata.IsRecovered(model.ResultJson, model.PublicId))
                    result[model.PublicId] = new(model, proof);
        }
        foreach (var candidate in current)
        {
            var old = await _db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.PublicId == candidate.ProposalId, ct);
            if (old.Status != ExecutionQueueStatuses.Failed || OperationalRecoveryMetadata.IsRecovered(old.ResultJson, old.PublicId)) continue;
            var preliminary = await ReadSynchronizationPacketAsync(old.Id, ct, lockRows: false);
            if (preliminary.Length != 1 || !HasTerminalSynchronizationLease(preliminary[0])) continue;
            var packet = await ReadSynchronizationPacketAsync(old.Id, ct);
            if (old.Status == ExecutionQueueStatuses.Failed && !OperationalRecoveryMetadata.IsRecovered(old.ResultJson, old.PublicId)
                && packet.Length == 1 && HasTerminalSynchronizationLease(packet[0])
                && await IsUnappliedAccountPreparationAsync(packet[0], personId, ct))
                result[old.PublicId] = new(packet[0], packet);
        }
        return result.Values.ToArray();
    }

    private IReadOnlyList<AccountAccessSynchronizationTarget>? ReadSynchronizationTargetsForRecovery(ExecutionQueueItem row, long personId)
    {
        try
        {
            if (row.JobType == ExecutionQueueTypes.AccessModelReconciliation && row.RequestSource == ExplicitSynchronizationSource
                && row.EntityType == nameof(Person) && row.EntityId == personId)
            {
                var checkpoint = PolicyAccessReconciliationCheckpoint.Read(row.ResultJson);
                return checkpoint?.EntityType == nameof(Person) && checkpoint.EntityId == personId
                    ? checkpoint.PersonScopes.GetValueOrDefault(personId)?.SynchronizationTargets?.ToArray() : null;
            }
            return ManualBusinessActionService.ReadSynchronizationRecoveryTargets(row, personId);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    internal static bool HasTerminalSynchronizationLease(ExecutionQueueItem row)
        => (row.Status is ExecutionQueueStatuses.Completed or ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected)
            && string.IsNullOrWhiteSpace(row.LockedByWorkerName) && row.LockedUntil is null;

    internal static bool HasNoExternalSynchronizationMutation(ExecutionQueueItem row)
        => !AccessRemediationExecutionPolicy.HasPossibleExternalMutation(row.Attempts, row.ResultJson)
            && (row.Attempts > 0 || row.Status is ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected);

    private async Task<bool> IsUnappliedAccountPreparationAsync(ExecutionQueueItem row, long personId, CancellationToken ct)
    {
        if (row.EntityType != nameof(Person) || row.EntityId != personId || row.Status != ExecutionQueueStatuses.Failed) return false;
        try
        {
            if (!IsAccountCreationPlan(row.PayloadJson)) return false;
            using var payload = JsonDocument.Parse(row.PayloadJson);
            var after = ReadAccountCreationSnapshot(row);
            var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleOrDefaultAsync(x => x.ExecutionQueueItemId == row.Id && !x.IsDeleted, ct);
            return after.PersonInternalId == personId && after.Plan is { PrepareOnly: true }
                && snapshot is not null && snapshot.AppliedAt is null && snapshot.EntityId == personId
                && snapshot.EntityType == nameof(Person) && SameAccountModelJson(snapshot.AfterJson, JsonSerializer.Serialize(after))
                && SameAccountModelJson(snapshot.BeforeJson, JsonSerializer.Serialize(after with { Request = null, Plan = null }))
                && SameAccountModelJson(snapshot.AfterJson, payload.RootElement.GetProperty("afterJson").GetString()!)
                && SameAccountModelJson(snapshot.BeforeJson, payload.RootElement.GetProperty("beforeJson").GetString()!)
                && payload.RootElement.GetProperty("governanceEntityType").GetString() == nameof(Account)
                && payload.RootElement.GetProperty("baseRowVersion").GetString() == after.PersonRowVersion;
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException) { return false; }
    }

    private async Task<ExecutionQueueItem[]> ReadSynchronizationPacketAsync(long rootId, CancellationToken ct, bool lockRows = true)
    {
        var known = new HashSet<long> { rootId };
        var rows = new Dictionary<long, ExecutionQueueItem>();
        var expanded = new HashSet<long>();
        while (true)
        {
            var ids = known.Order().ToArray();
            var query = !lockRows ? ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, ids) : _db.Database.IsSqlServer()
                ? _db.ExecutionQueueItems.FromSqlInterpolated($"SELECT * FROM [sataxis].[ExecutionQueueItem] WITH (UPDLOCK,HOLDLOCK) WHERE Id IN (SELECT value FROM OPENJSON({JsonSerializer.Serialize(ids)}) WITH (value bigint '$'))")
                : _db.ExecutionQueueItems.Where(x => ids.Contains(x.Id));
            foreach (var row in await query.AsNoTracking().IgnoreQueryFilters().ToArrayAsync(ct))
            {
                if (lockRows && !HasTerminalSynchronizationLease(row))
                    throw new ResourceVersionConflictException("Un trabajo de la sincronización anterior cambió durante la comprobación. No se liberó su bloqueo.");
                rows[row.Id] = row;
            }
            var frontier = known.Where(x => expanded.Add(x)).ToArray();
            if (frontier.Length == 0) break;
            var children = !lockRows ? ExecutionQueueDependencyQuery.ReadCommittedForParents(_db, frontier) : _db.Database.IsSqlServer()
                ? _db.ExecutionQueueItems.FromSqlInterpolated($"SELECT * FROM [sataxis].[ExecutionQueueItem] WITH (UPDLOCK,HOLDLOCK) WHERE ParentExecutionQueueItemId IN (SELECT value FROM OPENJSON({JsonSerializer.Serialize(frontier)}) WITH (value bigint '$'))")
                : _db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId.HasValue && frontier.Contains(x.ParentExecutionQueueItemId.Value));
            foreach (var child in await children.AsNoTracking().IgnoreQueryFilters().ToArrayAsync(ct)) known.Add(child.Id);
            var taskIds = rows.Values.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId.HasValue)
                .Select(x => x.EntityId!.Value).Distinct().ToArray();
            var originatingTasks = await _db.AccessRemediationTaskOrigins.IgnoreQueryFilters()
                .Where(x => ids.Contains(x.ExecutionQueueItemId)).Select(x => x.AccessRemediationTaskId).ToArrayAsync(ct);
            taskIds = taskIds.Concat(originatingTasks).Distinct().ToArray();
            if (taskIds.Length > 0)
            {
                var attempts = !lockRows ? ExecutionQueueDependencyQuery.ReadCommittedForEntities(_db, nameof(AccessRemediationTask), taskIds) : _db.Database.IsSqlServer()
                    ? _db.ExecutionQueueItems.FromSqlInterpolated($"SELECT * FROM [sataxis].[ExecutionQueueItem] WITH (UPDLOCK,HOLDLOCK) WHERE EntityType={nameof(AccessRemediationTask)} AND EntityId IN (SELECT value FROM OPENJSON({JsonSerializer.Serialize(taskIds)}) WITH (value bigint '$'))")
                    : _db.ExecutionQueueItems.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId.HasValue && taskIds.Contains(x.EntityId.Value));
                foreach (var attempt in await attempts.AsNoTracking().IgnoreQueryFilters().ToArrayAsync(ct)) known.Add(attempt.Id);
            }
        }
        if (rows.Count != known.Count) return [];
        foreach (var row in rows.Values)
        {
            var seen = new HashSet<long>();
            var next = row;
            while (next.ParentExecutionQueueItemId is long parentId && rows.TryGetValue(parentId, out var parent))
            {
                if (!seen.Add(next.Id)) return [];
                next = parent;
            }
        }
        return rows.Values.ToArray();
    }

    private async Task<Guid> SynchronizationRecoveryActorAsync(ExecutionQueueItem request, CancellationToken ct)
    {
        var seen = new HashSet<long>();
        var row = request;
        while (seen.Add(row.Id))
        {
            if (row.RequestedBySysUserId is long userId)
                return await _db.SysUsers.Where(x => x.Id == userId && !x.IsDeleted && x.IsActive).Select(x => x.PublicId).SingleAsync(ct);
            if (!row.ParentExecutionQueueItemId.HasValue) break;
            row = await _db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == row.ParentExecutionQueueItemId, ct);
        }
        throw new InvalidOperationException("No se pudo identificar al solicitante de la recuperación automática.");
    }
}
