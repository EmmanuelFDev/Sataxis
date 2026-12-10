using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal sealed class AccessPolicyExceptionImpactService(SataxisDbContext db)
{
    public static AccessPolicyException Copy(AccessPolicyException value) => new()
    {
        Id = value.Id, PublicId = value.PublicId, IsDeleted = value.IsDeleted,
        CertificationCampaignId = value.CertificationCampaignId, CertificationItemId = value.CertificationItemId,
        AccessDeviationId = value.AccessDeviationId, ApprovedBySysUserId = value.ApprovedBySysUserId,
        Status = value.Status, ExpiresAt = value.ExpiresAt, Justification = value.Justification
    };

    public async Task<Guid?> RegisterAsync(AccessPolicyException? before, AccessPolicyException after,
        CancellationToken cancellationToken, long? originTaskId = null)
    {
        var beforeJson = await SnapshotAsync(before, cancellationToken);
        var afterJson = await SnapshotAsync(after, cancellationToken);
        var expiryTypeToKeep = HasAuthority(after) && after.ExpiresAt > DateTimeOffset.UtcNow
            ? $"AccessPolicyExceptionExpiration:{after.ExpiresAt.UtcTicks}" : null;
        var obsoleteExpirations = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
            .Where(x => !x.IsDeleted && x.EntityId == after.Id && x.RequestSource == "SATAxis.AccessPolicyException"
                && x.EntityType.StartsWith("AccessPolicyExceptionExpiration:") && x.EntityType != expiryTypeToKeep
                && x.Attempts == 0 && (x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Queued
                    || x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Retry))
            .ToListAsync(cancellationToken);
        foreach (var obsolete in obsoleteExpirations)
            await new SATAxis.Infrastructure.Services.ExecutionQueueService(db).CancelByInternalIdAsync(obsolete.Id,
                "Vencimiento cancelado porque cambió o se retiró la excepción que lo originó.", cancellationToken);
        if (beforeJson == afterJson || (!HasAuthority(before) && !HasAuthority(after)))
            return null;
        var oldTarget = HasAuthority(before) ? await ResolveTargetAsync(before!, false, cancellationToken) : null;
        var newTarget = HasAuthority(after) ? await ResolveTargetAsync(after, true, cancellationToken) : null;
        if (oldTarget is not null && newTarget is not null && oldTarget != newTarget)
            throw new InvalidOperationException("Una excepción aprobada no puede cambiar su Identidad, Cuenta ni acceso objetivo. Registre una excepción nueva.");
        if (newTarget is not null)
        {
            var relatedTasks = await db.AccessRemediationTasks.Where(x => !x.IsDeleted && x.AccountId == newTarget.AccountId
                && ((newTarget.TechnicalRoleId != null && x.TechnicalRoleId == newTarget.TechnicalRoleId)
                    || (newTarget.TechnicalPermissionId != null && x.TechnicalPermissionId == newTarget.TechnicalPermissionId)))
                .ToListAsync(cancellationToken);
            await ValidateRemediationsAsync(relatedTasks, cancellationToken);
        }
        var targets = new[] { oldTarget, newTarget }.OfType<AccessPolicyExceptionImpactTarget>()
            .Where(x => x.PersonId is > 0 && x.AccountId is > 0).Distinct().ToArray();
        // Una excepción de riesgo sin objetivo técnico no se convierte en una fuente de acceso.
        if (targets.Length == 0)
            return null;
        var now = DateTimeOffset.UtcNow;
        var removesSource = oldTarget is not null && (newTarget != oldTarget || after.ExpiresAt <= now);
        var allowsGrant = newTarget is not null && after.ExpiresAt > now
            && (oldTarget is null || before!.ExpiresAt <= now);
        var currentScope = BuildScopes(targets, removesSource, allowsGrant);
        var cause = await RegisterTaskAsync(after, nameof(AccessPolicyException), currentScope,
            beforeJson, afterJson, now, "Reevaluar acceso por cambio de excepción", originTaskId, cancellationToken);
        if (newTarget is not null && after.ExpiresAt > now)
        {
            var expiryType = $"AccessPolicyExceptionExpiration:{after.ExpiresAt.UtcTicks}";
            if (!await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().AnyAsync(x => !x.IsDeleted
                    && x.EntityType == expiryType && x.EntityId == after.Id
                    && x.Status != ExecutionQueueStatuses.Cancelled && x.Status != ExecutionQueueStatuses.Rejected, cancellationToken))
                await RegisterTaskAsync(after, expiryType, BuildScopes([newTarget], true, false), afterJson, afterJson,
                    after.ExpiresAt.AddTicks(1), "Reevaluar acceso por vencimiento de excepción", originTaskId, cancellationToken);
        }
        return cause.PublicId;
    }

    public static PolicyAccessReconciliationScope ReadScope(string payloadJson, long personId)
    {
        using var payload = JsonDocument.Parse(payloadJson);
        var scopes = payload.RootElement.GetProperty("reconciliationScopes")
            .Deserialize<Dictionary<long, PolicyAccessReconciliationScope>>()
            ?? throw new InvalidOperationException("La causa de excepción no conserva su alcance de reconciliación.");
        return scopes.GetValueOrDefault(personId) ?? PolicyAccessReconciliationScope.Empty;
    }

    public async Task ValidateRemediationsAsync(IReadOnlyCollection<AccessRemediationTask> tasks, CancellationToken cancellationToken)
    {
        if (tasks.Any(x => x.Status is AccessRemediationStatuses.Running or AccessRemediationStatuses.PendingExecution
                || (x.Status == AccessRemediationStatuses.Failed && x.ExecutedAt.HasValue)))
            throw new InvalidOperationException("La excepción requiere finalizar o verificar primero la remediación que tiene ejecución pendiente o efectos físicos sin resolver.");
        var ids = tasks.Select(x => x.Id).ToArray();
        if (ids.Length > 0 && await db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters().AnyAsync(x =>
                !x.IsDeleted && x.EntityType == nameof(AccessRemediationTask) && x.EntityId.HasValue && ids.Contains(x.EntityId.Value)
                && (x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Scheduled
                    || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Retry
                    || x.Status == ExecutionQueueStatuses.Paused), cancellationToken))
            throw new InvalidOperationException("La remediación conserva un trabajo activo. Finalice o cancele ese trabajo antes de aprobar la excepción.");
    }

    private async Task<AccessPolicyExceptionImpactTarget?> ResolveTargetAsync(AccessPolicyException exception,
        bool requireAccount, CancellationToken cancellationToken)
    {
        var target = exception.CertificationItemId.HasValue
            ? await db.CertificationItems.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.Id == exception.CertificationItemId)
                .Select(x => new AccessPolicyExceptionImpactTarget(x.PersonId, x.AccountId, x.TechnicalRoleId, x.TechnicalPermissionId))
                .SingleOrDefaultAsync(cancellationToken)
            : exception.AccessDeviationId.HasValue
                ? await db.AccessDeviations.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => x.Id == exception.AccessDeviationId)
                    .Select(x => new AccessPolicyExceptionImpactTarget(x.PersonId, x.AccountId, x.TechnicalRoleId, x.TechnicalPermissionId))
                    .SingleOrDefaultAsync(cancellationToken)
                : null;
        if (target is null || (target.TechnicalRoleId is not > 0 && target.TechnicalPermissionId is not > 0))
            return null;
        if (target.PersonId is not > 0 || target.AccountId is not > 0)
        {
            if (requireAccount)
                throw new InvalidOperationException("La excepción de acceso requiere una Identidad y una Cuenta identificadas en el ítem o desvío. La identidad desconocida no autoriza otra Cuenta.");
            return null;
        }
        if (requireAccount && !await db.Accounts.IgnoreQueryFilters().AsNoTracking().AnyAsync(x =>
                x.Id == target.AccountId && x.PersonId == target.PersonId && !x.IsDeleted, cancellationToken))
            throw new InvalidOperationException("La Cuenta del ítem o desvío ya no pertenece a la Identidad de la excepción.");
        return target;
    }

    private static Dictionary<long, PolicyAccessReconciliationScope> BuildScopes(IEnumerable<AccessPolicyExceptionImpactTarget> targets,
        bool removesSource, bool allowsGrant)
        => targets.GroupBy(x => x.PersonId!.Value).ToDictionary(x => x.Key, group =>
            new PolicyAccessReconciliationScope([], group.Where(x => x.TechnicalRoleId.HasValue).Select(x => x.TechnicalRoleId!.Value).Distinct().ToArray(),
                group.Where(x => x.TechnicalPermissionId.HasValue).Select(x => x.TechnicalPermissionId!.Value).Distinct().ToArray(),
                AccountIds: group.Select(x => x.AccountId!.Value).Distinct().ToArray(), ReconcileRemovedTargets: removesSource,
                GrantTechnicalRoleIds: allowsGrant ? group.Where(x => x.TechnicalRoleId.HasValue).Select(x => x.TechnicalRoleId!.Value).Distinct().ToArray() : [],
                GrantTechnicalPermissionIds: allowsGrant ? group.Where(x => x.TechnicalPermissionId.HasValue).Select(x => x.TechnicalPermissionId!.Value).Distinct().ToArray() : []));

    private async Task<ExecutionQueueItem> RegisterTaskAsync(AccessPolicyException exception, string entityType,
        Dictionary<long, PolicyAccessReconciliationScope> scopes, string beforeJson, string afterJson,
        DateTimeOffset availableAt, string action, long? originTaskId, CancellationToken cancellationToken)
    {
        var people = scopes.Keys.Order().ToArray();
        var now = DateTimeOffset.UtcNow;
        var task = await ExecutionQueueModelRegistration.RegisterNewAsync(db, new ExecutionQueueItem
        {
            QueueName = "iam-access", JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = entityType, EntityId = exception.Id, OperationType = ExecutionOperationTypes.Reconcile,
            Status = availableAt > now ? ExecutionQueueStatuses.Scheduled : ExecutionQueueStatuses.Queued,
            AvailableAt = availableAt, MaxAttempts = 3, RequestSource = "SATAxis.AccessPolicyException",
            CorrelationId = exception.PublicId.ToString("N"), ProgressMessage = action,
            ParentExecutionQueueItemId = entityType == nameof(AccessPolicyException) ? originTaskId : null,
            RequestedBySysUserId = originTaskId.HasValue
                ? await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, [originTaskId.Value]).AsNoTracking().Select(x => x.RequestedBySysUserId).SingleAsync(cancellationToken)
                : db.CurrentActorId,
            PayloadJson = JsonSerializer.Serialize(new
            {
                action, entityType = "AccessPolicyExceptionReconciliation", entityId = exception.Id,
                sourceName = $"Excepción de acceso {exception.PublicId}",
                exceptionId = exception.PublicId, beforeJson, afterJson, reconciliationScopes = scopes,
                expirationAt = entityType.StartsWith("AccessPolicyExceptionExpiration:", StringComparison.Ordinal)
                    ? availableAt : (DateTimeOffset?)null,
                personIds = people, affectedPersons = people.Length, execute = true, dryRun = false,
                reason = action, originExecutionQueueItemId = originTaskId
            }),
            ResultJson = new PolicyAccessReconciliationCheckpoint(entityType, exception.Id, scopes)
                .Write(JsonSerializer.Serialize(new { approved = true, approvedAt = now }))
        }, people, declaredResources: null, baseSnapshotJson: beforeJson, cancellationToken);
        await TemporalAccessDestinationBinding.CaptureAsync(db, task, cancellationToken);
        if (entityType == nameof(AccessPolicyException))
        {
            db.AccessChangeEntitySnapshots.Add(new AccessChangeEntitySnapshot { ExecutionQueueItemId = task.Id,
                EntityType = entityType, EntityId = exception.Id, BeforeJson = beforeJson, AfterJson = afterJson,
                AppliedAt = now, Status = AccessChangeSnapshotStatuses.Applied });
            await db.SaveChangesAsync(cancellationToken);
        }
        return task;
    }

    private static bool HasAuthority(AccessPolicyException? exception)
        => exception is { IsDeleted: false, ApprovedBySysUserId: not null }
           && exception.Status is "" or "Active" or "Activo" or "Approved";

    private async Task<string> SnapshotAsync(AccessPolicyException? value, CancellationToken cancellationToken)
    {
        if (value is null)
            return "{}";
        var itemId = value.CertificationItemId.HasValue ? await db.CertificationItems.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == value.CertificationItemId).Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(cancellationToken) : null;
        var deviationId = value.AccessDeviationId.HasValue ? await db.AccessDeviations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == value.AccessDeviationId).Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(cancellationToken) : null;
        var approverId = value.ApprovedBySysUserId.HasValue ? await db.SysUsers.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == value.ApprovedBySysUserId).Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(cancellationToken) : null;
        return JsonSerializer.Serialize(new
        {
            id = value.PublicId, certificationItemId = itemId, accessDeviationId = deviationId,
            approvedBySysUserId = approverId, value.Status, value.ExpiresAt, value.IsDeleted
        });
    }
}
