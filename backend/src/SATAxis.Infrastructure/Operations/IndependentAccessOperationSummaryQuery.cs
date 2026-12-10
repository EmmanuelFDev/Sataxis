using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Operaciones de acceso sin una solicitud visible que ya las resuma.</summary>
internal static class IndependentAccessOperationSummaryQuery
{
    private sealed record QueueReference(long Id, Guid PublicId, long? EntityId, long? ParentExecutionQueueItemId,
        bool IsDeleted, bool HasAdministrativeClosure);

    private static IQueryable<QueueReference> QueueReferences(SataxisDbContext db, IQueryable<ExecutionQueueItem> query)
        => db.Database.IsSqlServer()
            ? query.Select(item => new QueueReference(item.Id, item.PublicId, item.EntityId, item.ParentExecutionQueueItemId,
                item.IsDeleted, EF.Functions.Collate(item.ResultJson, "Latin1_General_100_BIN2").Contains(AdministrativeClosureMetadata.PropertyName)))
            : query.Select(item => new QueueReference(item.Id, item.PublicId, item.EntityId, item.ParentExecutionQueueItemId,
                item.IsDeleted, item.ResultJson.Contains(AdministrativeClosureMetadata.PropertyName, StringComparison.Ordinal)));

    private static async Task<IReadOnlyDictionary<long, QueueReference>> QueueAncestorsAsync(SataxisDbContext db,
        IReadOnlyCollection<QueueReference> tasks, CancellationToken ct)
    {
        var result = tasks.Where(item => item.Id > 0).DistinctBy(item => item.Id).ToDictionary(item => item.Id);
        var frontier = tasks.Where(item => item.ParentExecutionQueueItemId.HasValue)
            .Select(item => item.ParentExecutionQueueItemId!.Value).Where(id => !result.ContainsKey(id)).Distinct().ToArray();
        while (frontier.Length > 0)
        {
            var parents = await QueueReferences(db, ExecutionQueueDependencyQuery.ReadCommittedForIds(db, frontier)
                .AsNoTracking().IgnoreQueryFilters()).ToArrayAsync(ct);
            foreach (var parent in parents) result.TryAdd(parent.Id, parent);
            frontier = parents.Where(item => item.ParentExecutionQueueItemId.HasValue)
                .Select(item => item.ParentExecutionQueueItemId!.Value).Where(id => !result.ContainsKey(id)).Distinct().ToArray();
        }
        return result;
    }

    public static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> LoadAsync(
        SataxisDbContext db, string ownerType, IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>> visibleGoverned, CancellationToken ct)
    {
        var owners = visibleGoverned.Keys.ToArray();
        if (owners.Length == 0) return new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>();
        var activeStatuses = new[] { AccessRemediationStatuses.Created, AccessRemediationStatuses.PendingApproval,
            AccessRemediationStatuses.Approved, AccessRemediationStatuses.PendingExecution, AccessRemediationStatuses.Running,
            AccessRemediationStatuses.Executed, AccessRemediationStatuses.VerificationPending, AccessRemediationStatuses.Failed };
        var exceptionOrigins = from origin in db.AccessRemediationTaskOrigins.IgnoreQueryFilters().AsNoTracking()
            join root in ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters() on origin.ExecutionQueueItemId equals root.Id
            where ownerType == nameof(AccessPolicyException) && !origin.IsDeleted && !root.IsDeleted
                && (root.EntityType == nameof(AccessPolicyException) || root.EntityType.StartsWith("AccessPolicyExceptionExpiration:"))
                && root.EntityId.HasValue && owners.Contains(root.EntityId.Value)
            select new { TaskId = origin.AccessRemediationTaskId, OwnerId = root.EntityId!.Value };
        var requestedDeviations = db.AccessDeviations.IgnoreQueryFilters().AsNoTracking()
            .Where(item => ownerType == nameof(AccessDeviation) && owners.Contains(item.Id));
        var caseTasks = from task in AccessRemediationDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            join deviation in db.AccessDeviations.IgnoreQueryFilters() on task.AccessDeviationId equals deviation.Id
            from requested in requestedDeviations.Where(item => item.Id == deviation.Id
                || item.AccessDeviationCaseId.HasValue && item.AccessDeviationCaseId == deviation.AccessDeviationCaseId)
            where !task.IsDeleted
            select new { TaskId = task.Id, OwnerId = requested.Id };
        var scopedOwners = ownerType == nameof(AccessPolicyException) ? await exceptionOrigins.Distinct().ToArrayAsync(ct)
            : ownerType == nameof(AccessDeviation) ? await caseTasks.Distinct().ToArrayAsync(ct) : [];
        var scopedIds = scopedOwners.Select(item => item.TaskId).Distinct().ToArray();
        var specificOrigin = ownerType is nameof(AccessPolicyException) or nameof(AccessDeviation);
        var rows = await (from task in AccessRemediationDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            join account in db.Accounts.IgnoreQueryFilters().AsNoTracking() on task.AccountId equals account.Id into accounts
            from account in accounts.DefaultIfEmpty()
            join item in db.CertificationItems.IgnoreQueryFilters().AsNoTracking() on task.CertificationItemId equals item.Id into items
            from item in items.DefaultIfEmpty()
            join role in db.TechnicalRoles.IgnoreQueryFilters().AsNoTracking() on (task.TechnicalRoleId ?? (item == null ? null : item.TechnicalRoleId)) equals role.Id into roles
            from role in roles.DefaultIfEmpty()
            join permission in db.TechnicalPermissions.IgnoreQueryFilters().AsNoTracking() on (task.TechnicalPermissionId ?? (item == null ? null : item.TechnicalPermissionId)) equals permission.Id into permissions
            from permission in permissions.DefaultIfEmpty()
            join link in db.AccountTechnicalConnections.IgnoreQueryFilters() on task.AccountTechnicalConnectionId equals link.Id into links
            from link in links.DefaultIfEmpty()
            join connector in db.Connectors.IgnoreQueryFilters() on (task.ConnectorId ?? (link == null ? null : (long?)link.ConnectorId)) equals connector.Id into connectors
            from connector in connectors.DefaultIfEmpty()
            let platform = account == null ? null : account.TechnicalPlatform
            let personId = task.PersonId ?? (item == null ? null : item.PersonId) ?? (account == null ? null : account.PersonId)
            let ownerId = ownerType == nameof(Person) ? personId
                : ownerType == nameof(Account) ? task.AccountId ?? (item == null ? null : item.AccountId)
                : ownerType == nameof(BusinessApplication) ? task.BusinessApplicationId ?? (item == null ? null : item.BusinessApplicationId)
                : ownerType == nameof(TechnicalPlatform) ? task.TechnicalPlatformId ?? (account == null ? null : (long?)account.TechnicalPlatformId)
                : ownerType == nameof(Connector) ? task.ConnectorId ?? (link == null ? null : (long?)link.ConnectorId)
                : ownerType == nameof(TechnicalConnection) ? connector == null ? null : (long?)connector.TechnicalConnectionId
                : ownerType == nameof(TechnicalRole) ? task.TechnicalRoleId ?? (item == null ? null : item.TechnicalRoleId)
                : ownerType == nameof(TechnicalPermission) ? task.TechnicalPermissionId ?? (item == null ? null : item.TechnicalPermissionId)
                : ownerType == nameof(CertificationCampaign) ? task.CertificationCampaignId ?? (item == null ? null : (long?)item.CertificationCampaignId)
                : ownerType == nameof(CertificationCampaignRun) ? item == null ? null : (long?)item.CertificationCampaignRunId
                : specificOrigin || ownerType == nameof(AccessRemediationTask) ? (long?)task.Id : null
            where !task.IsDeleted && ownerId.HasValue && (specificOrigin ? scopedIds.Contains(task.Id) : owners.Contains(ownerId.Value)) && EF.Constant(activeStatuses).Contains(task.Status)
                && !(task.IsDryRunOnly && task.Status == AccessRemediationStatuses.Executed)
            select new { task.Id, task.PublicId, OwnerId = ownerId!.Value,
                AccountName = account == null ? "" : account.Username,
                Account = account == null ? "" : account.Username
                    + (platform == null ? "" : " · " + platform.Name),
                task.TaskNumber, task.RemediationType, task.RecommendedAction, task.Status, task.RequiredApprovalCount, task.ApprovalCount,
                task.CreatedAt, task.ExecutedAt, task.VerifiedAt, task.ErrorMessage, task.ResultSummary, task.IsDryRunOnly,
                HasTechnicalTarget = task.TechnicalRoleId.HasValue || task.TechnicalPermissionId.HasValue
                    || item != null && (item.TechnicalRoleId.HasValue || item.TechnicalPermissionId.HasValue),
                AccessLabel = role != null ? "Rol técnico " + role.Name : permission != null ? "Permiso técnico " + permission.Name
                    : item == null ? "" : item.AccessDisplayName }).ToArrayAsync(ct);
        if (specificOrigin)
        {
            var ownersByTask = scopedOwners.ToLookup(item => item.TaskId, item => item.OwnerId);
            rows = rows.SelectMany(row => ownersByTask[row.Id].Select(owner => row with { OwnerId = owner })).ToArray();
        }
        rows = rows.DistinctBy(row => (row.OwnerId, row.Id)).ToArray();
        if (rows.Length == 0) return new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>();

        var ids = rows.Select(row => row.Id).ToArray();
        var origins = await db.AccessRemediationTaskOrigins.IgnoreQueryFilters().AsNoTracking()
            .Where(origin => !origin.IsDeleted && ids.Contains(origin.AccessRemediationTaskId))
            .Select(origin => new { TaskId = origin.AccessRemediationTaskId, QueueId = origin.ExecutionQueueItemId }).ToArrayAsync(ct);
        var originIds = origins.Select(origin => origin.QueueId).Distinct().ToArray();
        var originQueue = originIds.Length == 0 ? [] : await QueueReferences(db, ExecutionQueueDependencyQuery.ReadCommittedForIds(db, originIds)
            .IgnoreQueryFilters().AsNoTracking()).ToArrayAsync(ct);
        var executions = await QueueReferences(db, ExecutionQueueDependencyQuery.ReadCommittedForEntities(db, nameof(AccessRemediationTask), ids)
            .IgnoreQueryFilters().AsNoTracking().Where(queue => !queue.IsDeleted)).ToArrayAsync(ct);
        var ancestors = await QueueAncestorsAsync(db, originQueue.Concat(executions).ToArray(), ct);
        var closureCandidates = ancestors.Values.Where(queue => !queue.IsDeleted && queue.HasAdministrativeClosure)
            .Select(queue => queue.Id).Distinct().ToArray();
        var closed = closureCandidates.Length == 0 ? [] : (await GovernedOperationSummaryQuery.ForTasksAsync(db,closureCandidates,false,ct))
            .Where(snapshot => snapshot.Summary.AdministrativeClosure is not null).Select(snapshot => snapshot.Task.PublicId).ToHashSet();
        var latestExecution = executions.Where(queue => queue.EntityId.HasValue).GroupBy(queue => queue.EntityId!.Value)
            .ToDictionary(group => group.Key,group => group.OrderByDescending(queue => queue.Id).First().Id);
        var originsByTask = origins.ToLookup(origin => origin.TaskId, origin => origin.QueueId);
        var executionByTask = executions.Where(queue => queue.EntityId.HasValue).ToLookup(queue => queue.EntityId!.Value, queue => queue.Id);
        var visibleIds = visibleGoverned.ToDictionary(pair => pair.Key, pair => pair.Value.Select(operation => operation.TaskId).ToHashSet());
        // Ocultar la raíz cerrada no convierte su fallo revisado en una intención
        // independiente. Un intento, cola o aprobación nuevos deben reaparecer.
        return rows.Where(row => !(row.Status == AccessRemediationStatuses.Failed
                && latestExecution.TryGetValue(row.Id,out var executionId) && HasMatchingAncestor(executionId,closed,ancestors))
            && !originsByTask[row.Id].Concat(executionByTask[row.Id])
                .Any(queueId => HasMatchingAncestor(queueId, visibleIds[row.OwnerId], ancestors)))
            .GroupBy(row => row.OwnerId).ToDictionary(group => group.Key, group => (IReadOnlyList<GovernedOperationSummaryDto>)group.Select(row =>
            {
                var verification = row.Status is AccessRemediationStatuses.Executed or AccessRemediationStatuses.VerificationPending;
                var state = row.Status switch {
                    AccessRemediationStatuses.PendingApproval => "PendingApproval",
                    AccessRemediationStatuses.Created when row.RequiredApprovalCount > row.ApprovalCount => "PendingApproval",
                    AccessRemediationStatuses.Created => "AccessRequested",
                    AccessRemediationStatuses.Approved => "ApprovedPendingExecution",
                    AccessRemediationStatuses.Running => "Running",
                    AccessRemediationStatuses.Failed => "RequiresAttention",
                    AccessRemediationStatuses.Executed or AccessRemediationStatuses.VerificationPending => "PendingVerification",
                    _ => "PendingExecution"
                };
                var review = !row.HasTechnicalTarget && row.RemediationType is ("ManualReview" or "ManualReviewRequired");
                var operation = review ? row.RemediationType
                    : AccessRemediationTaskService.NormalizeRemediationOperation(row.RemediationType, row.RecommendedAction, null);
                var operationLabel = review
                    ? AccessTaskOperationLabels.Access(row.RemediationType)
                    : row.RemediationType is "ManualReview" or "ManualReviewRequired"
                        ? operation == ExecutionOperationTypes.Revoke ? "Revocar acceso" : "Otorgar acceso"
                        : AccessTaskOperationLabels.Access(row.RemediationType);
                var compactSummary = CompactFailureSummary(row.AccountName,
                    AccessRemediationFailureCodes.GetManualRetryFailureCode(row.ResultSummary));
                return new GovernedOperationSummaryDto(row.PublicId, nameof(AccessRemediationTask), row.PublicId, operation,
                    "", row.Status, state, $"{row.TaskNumber} · {row.RecommendedAction}",
                    null, null, "", row.CreatedAt, row.CreatedAt, null, null, true, false,
                    false, verification ? "PendingVerification" : "Pending",
                    ExecutionQueuePublicSerialization.SanitizeText(row.ErrorMessage), null,
                    new(0, 0, 0, 0, 0) { VerificationPending = verification ? 1 : 0 }) {
                    CanManageFromContext = PendingOperationContextPolicy.CanManageAccess(ownerType),
                    TaskKind = nameof(AccessRemediationTask), ElementTypeLabel = "Acceso", ActionLabel = review ? "Revisión" : null,
                    OperationLabel = operationLabel,
                    CompactElementLabel = string.IsNullOrWhiteSpace(row.AccountName) ? null : row.AccountName,
                    CompactSummary = compactSummary,
                    ElementLabel = string.Join(" · ",
                            new[] { string.IsNullOrEmpty(row.Account) ? null : $"Cuenta {row.Account}",
                                string.IsNullOrEmpty(row.AccessLabel) ? $"Acceso {row.TaskNumber}" : row.AccessLabel }.Where(label => label is not null))
                };
            }).ToArray());
    }

    private static string? CompactFailureSummary(string accountName, string? failureCode)
    {
        if (string.IsNullOrWhiteSpace(accountName)) return null;
        var account = $"la Cuenta {accountName}";
        return failureCode switch
        {
            AccessRemediationFailureCodes.IdentityNotFound =>
                $"No se encontró {account} dentro del alcance del Conector.",
            AccessRemediationFailureCodes.IdentityQueryFailed =>
                $"No se pudo verificar {account} porque falló la consulta de identidad externa.",
            AccessRemediationFailureCodes.IdentityConflict =>
                $"{char.ToUpperInvariant(account[0])}{account[1..]} tiene un conflicto de vinculación externa.",
            AccessRemediationFailureCodes.IdentityRecreated =>
                $"La identidad externa de {account} cambió y requiere revisión.",
            AccessRemediationFailureCodes.IdentityConfigurationMissing =>
                $"No se pudo verificar {account} porque falta configurar su vinculación externa.",
            AccessRemediationFailureCodes.IdentityUnverified =>
                $"No se pudo verificar {account} de forma inequívoca.",
            AccessRemediationFailureCodes.ObservationFailed =>
                $"No se pudo observar el estado externo de {account}.",
            _ => null
        };
    }

    private static bool HasMatchingAncestor(long id, HashSet<Guid> visible,
        IReadOnlyDictionary<long, QueueReference> ancestors)
    {
        var visited = new HashSet<long>();
        while (visited.Add(id) && ancestors.TryGetValue(id, out var queue))
        {
            if (!queue.IsDeleted && visible.Contains(queue.PublicId)) return true;
            if (!queue.ParentExecutionQueueItemId.HasValue) break;
            id = queue.ParentExecutionQueueItemId.Value;
        }
        return false;
    }
}
