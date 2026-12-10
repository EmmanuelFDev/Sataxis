using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services.Sap;

namespace SATAxis.Infrastructure.Operations;

internal static partial class ModelChangeAdmissionGuard
{
    internal const string ExternalEffectMessage =
        "Hay una escritura en curso o pendiente de verificación sobre el destino de acceso afectado. Conserve los cambios y vuelva a intentar cuando se confirme el resultado.";

    internal sealed class Destination
    {
        internal required AccessRemediationTask Task { get; init; }
        internal long? ConnectionId { get; init; }
        internal long? ResourceId { get; init; }
        internal long? LinkId { get; init; }
    }
    internal sealed record Effect(ExecutionQueueItem Work, Destination Destination)
    {
        internal AccessRemediationTask Task => Destination.Task;
    }

    // Resolver por FK también para trabajos anteriores que sólo guardaban el ID de tarea.
    // Una relación retirada debe seguir identificando una escritura todavía sin verificar.
    internal static IQueryable<Destination> Destinations(SataxisDbContext db, IQueryable<AccessRemediationTask> tasks)
        => tasks.Select(task => new Destination
        {
            Task = task,
            ConnectionId = db.Connectors.IgnoreQueryFilters().Where(x => x.Id == task.ConnectorId)
                .Select(x => (long?)x.TechnicalConnectionId).FirstOrDefault()
            ?? db.AccountTechnicalConnections.IgnoreQueryFilters().Where(x => x.Id == task.AccountTechnicalConnectionId)
                .Select(x => (long?)x.TechnicalConnectionId).FirstOrDefault(),
            ResourceId = task.TechnicalPermissionId != null
                ? db.TechnicalPermissions.IgnoreQueryFilters().Where(x => x.Id == task.TechnicalPermissionId)
                    .Select(x => (long?)x.TechnicalAccessResourceId).FirstOrDefault()
                : db.TechnicalRoles.IgnoreQueryFilters().Where(x => x.Id == task.TechnicalRoleId)
                    .Select(x => x.TechnicalAccessResourceId).FirstOrDefault(),
            LinkId = db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == task.ApplicationConnectorAccountRecipientId)
                .Select(x => (long?)x.BusinessApplicationConnectorId).FirstOrDefault()
        });

    internal static bool HoldsDestination(ExecutionQueueItem work, AccessRemediationTask task)
    {
        if (work.IsDeleted || task.IsDeleted || task.IsDryRunOnly
            || AccessRemediationExecutionPolicy.IsReadOnlyRemediation(task.RemediationType)
            || work.JobType is not (ExecutionQueueTypes.AccessRemediationExecution
                or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission)) return false;
        if (work.Status == ExecutionQueueStatuses.Running) return true;
        if (task.Status == AccessRemediationStatuses.Verified
            || OperationalRecoveryMetadata.IsRecovered(work.ResultJson, work.PublicId)) return false;
        if (work.Status == ExecutionQueueStatuses.Completed)
            return task.Status == AccessRemediationStatuses.VerificationPending;
        // Una cancelación administrativa, una pausa o una nueva fecha no comprueban
        // que el envío anterior haya terminado sin efecto.
        return AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(work.Attempts, work.ResultJson);
    }

    internal static async Task<Effect[]> ActiveEffectsAsync(SataxisDbContext db, CancellationToken ct)
    {
        var rows = await (from q in ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            join destination in Destinations(db, db.AccessRemediationTasks.IgnoreQueryFilters().AsNoTracking())
                on q.EntityId equals (long?)destination.Task.Id
            let t = destination.Task
            where !q.IsDeleted && !t.IsDeleted && !t.IsDryRunOnly && q.EntityType == nameof(AccessRemediationTask)
                && (q.JobType == ExecutionQueueTypes.AccessRemediationExecution
                    || q.JobType == ExecutionQueueTypes.GrantPermission || q.JobType == ExecutionQueueTypes.RevokePermission)
                && (q.Status == ExecutionQueueStatuses.Running || q.Status == ExecutionQueueStatuses.Failed
                    || q.Status != ExecutionQueueStatuses.Completed && q.Attempts > 0
                    || q.Status == ExecutionQueueStatuses.Completed && t.Status == AccessRemediationStatuses.VerificationPending)
            orderby q.Id descending
            select new Effect(q, destination)).ToArrayAsync(ct);
        var effects = rows.Where(x => HoldsDestination(x.Work, x.Task)).ToList();
        // Antes de la FK tipada, el identificador se persistía sólo en el payload.
        // No usar el EntityId de otra entidad como si fuera el de la remediación.
        var legacy = await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            .Where(q => !q.IsDeleted && (q.EntityType != nameof(AccessRemediationTask) || !(q.EntityId > 0))
                && (q.JobType == ExecutionQueueTypes.AccessRemediationExecution
                    || q.JobType == ExecutionQueueTypes.GrantPermission || q.JobType == ExecutionQueueTypes.RevokePermission)
                && (q.Status == ExecutionQueueStatuses.Running || q.Status != ExecutionQueueStatuses.Completed && q.Attempts > 0
                    || q.Status == ExecutionQueueStatuses.Failed || q.Status == ExecutionQueueStatuses.Completed
                        && db.AccessRemediationTasks.Any(t => t.Status == AccessRemediationStatuses.VerificationPending)))
            .ToArrayAsync(ct);
        var resolved = legacy.Select(q => (Work: q, Id: AccessRemediationQueueReference.ResolveTaskId(
            q.EntityType, q.EntityId, q.PayloadJson))).Where(x => x.Id > 0).ToArray();
        if (resolved.Length > 0)
        {
            var ids = resolved.Select(x => x.Id).Distinct().ToArray();
            var destinations = await Destinations(db, db.AccessRemediationTasks.AsNoTracking().Where(x => ids.Contains(x.Id)))
                .ToDictionaryAsync(x => x.Task.Id, ct);
            foreach (var (work, id) in resolved)
                if (destinations.TryGetValue(id, out var destination) && HoldsDestination(work, destination.Task))
                    effects.Add(new(work, destination));
        }
        // La verificación SAP conserva el fallo original. Su confirmación se guarda
        // en el intento único de la tarea y puede preceder al cierre de observación.
        var failed = effects.Where(x => x.Work.Status == ExecutionQueueStatuses.Failed
            && x.Work.JobType == ExecutionQueueTypes.AccessRemediationExecution).Select(x => x.Work.Id).ToArray();
        if (failed.Length > 0)
        {
            var recoveries = await (from attempt in db.Set<SapRoleWriteAttempt>().AsNoTracking()
                join owner in ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
                    on attempt.RecoveryExecutionQueueItemId equals (long?)owner.Id
                where !attempt.IsDeleted && attempt.ResolvedAt != null && !owner.IsDeleted
                    && owner.ParentExecutionQueueItemId.HasValue && failed.Contains(owner.ParentExecutionQueueItemId.Value)
                    && owner.JobType == ExecutionQueueTypes.AccessRemediationObservation && owner.RequestSource == "SapRoleRecovery"
                    && owner.EntityType == nameof(AccessRemediationTask) && owner.EntityId == attempt.AccessRemediationTaskId
                select new { Attempt = attempt, Parent = owner.ParentExecutionQueueItemId.GetValueOrDefault(), owner.PayloadJson }).ToArrayAsync(ct);
            foreach (var row in recoveries)
                if (ConfirmedSapRecovery(row.Attempt, row.PayloadJson))
                    effects.RemoveAll(x => x.Work.Id == row.Parent && x.Task.Id == row.Attempt.AccessRemediationTaskId);
        }
        return effects.OrderByDescending(x => x.Work.Id).ToArray();
    }

    private static bool ConfirmedSapRecovery(SapRoleWriteAttempt attempt, string payload)
    {
        try
        {
            using var request = JsonDocument.Parse(payload);
            var data = request.RootElement;
            if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("sapRecovery", out var approval)
                || !data.TryGetProperty("targetFingerprint", out var target) || target.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(attempt.TargetFingerprint) || target.GetString() != attempt.TargetFingerprint) return false;
            var observation = JsonSerializer.Deserialize<SapRoleRecoveryResolution>(attempt.ResolutionJson);
            return observation is { Assignments: not null, Approval: { } confirmed }
                && confirmed.AttemptId == attempt.PublicId && confirmed.ConfirmingSysUserId != Guid.Empty
                && confirmed.ConfirmedAt != default && confirmed.ConfirmedAt <= observation.ObservedAt
                && !string.IsNullOrWhiteSpace(confirmed.Comment) && !string.IsNullOrWhiteSpace(confirmed.EvidenceReference)
                && approval.Deserialize<SapRoleRecoveryApproval>() == confirmed
                && observation.ObservedAt == attempt.ResolvedAt && observation.TargetFingerprint == attempt.TargetFingerprint
                && observation.AccountName == attempt.AccountName && observation.SapClient == attempt.SapClient;
        }
        catch (JsonException) { return false; }
    }

    internal static bool TouchesDestination(IReadOnlyList<ModelChangeAdmissionScope> scopes,
        IReadOnlyList<long>? people, AccessRemediationTask task, Destination? destination = null)
    {
        bool Writes(string type, long? id) => id > 0 && scopes.Any(x => x.Writes && x.EntityType == type
            && x.EntityId == id && x.Projection != "person-notes");
        if (Writes(nameof(Account), task.AccountId)
            || Writes(nameof(AccountTechnicalConnection), task.AccountTechnicalConnectionId)
            || Writes(nameof(ApplicationConnectorAccountRecipient), task.ApplicationConnectorAccountRecipientId)
            || Writes(nameof(TechnicalConnection), destination?.ConnectionId)
            || Writes(nameof(TechnicalAccessResource), destination?.ResourceId)
            || Writes(nameof(BusinessApplicationConnector), destination?.LinkId)
            || Writes(nameof(Connector), task.ConnectorId) || Writes(nameof(TechnicalPlatform), task.TechnicalPlatformId)
            || Writes(nameof(BusinessApplication), task.BusinessApplicationId)
            || Writes(nameof(TechnicalRole), task.TechnicalRoleId)
            || Writes(nameof(TechnicalPermission), task.TechnicalPermissionId)) return true;
        if (task.PersonId is not long person || !(Writes(nameof(Person), person) || people?.Contains(person) == true)) return false;
        var targets = scopes.Where(x => x.EntityType is nameof(TechnicalRole) or nameof(TechnicalPermission)).ToArray();
        return targets.Length == 0 || task.TechnicalPermissionId is null && task.TechnicalRoleId is null
            || targets.Any(x => x.EntityType == nameof(TechnicalRole) ? x.EntityId == task.TechnicalRoleId
                : x.EntityId == task.TechnicalPermissionId);
    }

    internal static async ValueTask<bool> IntersectsModelAsync(SataxisDbContext db, ExecutionQueueItem work,
        Destination destination, CancellationToken ct)
    {
        if (!GovernedExecutionQueueJobTypes.Contains(work.JobType) || work.EntityId is not > 0) return false;
        try
        {
            var evidence = ReadEvidence(work);
            var proposal = ReadProposal(work);
            return await IntersectsModelAsync(db, evidence?.Scopes ?? [new(work.EntityType, work.EntityId.Value, true)],
                proposal, destination, ct);
        }
        catch (ResourceVersionConflictException) { return true; }
    }

    private static async ValueTask<bool> IntersectsModelAsync(SataxisDbContext db,
        IReadOnlyList<ModelChangeAdmissionScope> scopes, Proposal proposal, Destination destination, CancellationToken ct)
    {
        if (!TouchesDestination(scopes, proposal.PersonIds, destination.Task, destination)) return false;
        if (proposal.OperationType == ExecutionOperationTypes.UpdateAttributes
            && proposal.UpdateIntent?.ChangedProperties is { Count: > 0 } fields
            && !scopes.Any(x => x.Writes && (x.EntityType != proposal.EntityType || x.EntityId != proposal.EntityId)))
        {
            if (proposal.EntityType == nameof(Person) && fields is ["notes"]
                || proposal.EntityType is nameof(Position) or nameof(LaborRole) && fields.All(x => x is "name" or "description"))
                return false;
            if (fields is not ["description"]) return true;
            var input = proposal.EntityType switch
            {
                nameof(BusinessApplication) => "applicationDescription",
                nameof(TechnicalConnection) => "connectionDescription",
                nameof(Connector) => "connectorDescription",
                nameof(TechnicalPermission) => "permissionDescription",
                nameof(TechnicalRole) => "roleDescription",
                _ => null
            };
            if (input is null || destination.Task.ConnectorId is not > 0) return true;
            return await TechnicalTemplateDependency.UsesAsync(db,
                db.Connectors.Where(x => x.Id == destination.Task.ConnectorId),
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { input, "description" }, ct, destination: destination.Task);
        }
        return true;
    }

    internal static async Task RequireLocalDestinationAsync(SataxisDbContext db, ModelChangeRequest request, CancellationToken ct)
    {
        var evidence = ReadEvidence(request.PayloadJson, request.EntityType, request.EntityId);
        if (evidence is null) return;
        var proposal = Read<Proposal>(request.PayloadJson);
        await RequireDestinationAsync(db, proposal, evidence.Scopes, ct);
    }

    private static async Task RequireDestinationAsync(SataxisDbContext db, Proposal proposal,
        IReadOnlyList<ModelChangeAdmissionScope> scopes, CancellationToken ct)
    {
        foreach (var conflict in await ActiveEffectsAsync(db, ct))
        {
            if (!await IntersectsModelAsync(db, scopes, proposal, conflict.Destination, ct)) continue;
            throw new ResourceVersionConflictException(ExternalEffectMessage, "DestinationVerification",
                new(conflict.Task.PublicId, "access", conflict.Work.Status == ExecutionQueueStatuses.Running
                    ? "Running" : "VerificationPending"));
        }
    }
}
