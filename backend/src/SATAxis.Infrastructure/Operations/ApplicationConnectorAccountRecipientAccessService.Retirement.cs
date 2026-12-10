using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private async Task StartRetirementAsync(Person person, Account account,
        ApplicationConnectorAccountRecipient link, string reason, CancellationToken cancellationToken,
        OperationReasonContext? reasonContext = null, long? originExecutionQueueItemId = null)
    {
        var running = await _db.AccessRemediationTasks.IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
            && x.ApplicationConnectorAccountRecipientId == link.Id
            && (x.Status == AccessRemediationStatuses.Running || x.Status == AccessRemediationStatuses.VerificationPending
                || x.Status == AccessRemediationStatuses.Executed), cancellationToken);
        if (running)
            throw new InvalidOperationException("El receptor tiene operaciones en ejecución o sin verificar. Deben resolverse antes de iniciar su retiro.");

        var calculation = await _effectiveAccess.CalculateAsync(person.Id, DateTimeOffset.UtcNow, cancellationToken)
            ?? throw new InvalidOperationException("No se pudo determinar el alcance del retiro del receptor.");
        var applicationId = link.BusinessApplicationConnector.BusinessApplicationId;
        var connectorId = link.BusinessApplicationConnector.ConnectorId;
        var expected = await ResolveExpectedPhysicalAccessForConnectorAsync(calculation, applicationId,
            account.TechnicalPlatformId, connectorId, account.Id, TechnicalPermissionOperationTypes.Grant, cancellationToken);
        var roles = expected.Roles.Keys.ToHashSet();
        var permissions = expected.Permissions.Keys.ToHashSet();
        var recorded = await ResolveRecordedRecipientAccessAsync(link, account, applicationId, connectorId, cancellationToken)
            ?? throw new InvalidOperationException("El receptor tiene una concesión o revocación fallida o con efecto externo posible o desconocido. Debe resolverse antes de iniciar su retiro.");
        var previousTasks = await _db.AccessRemediationTasks.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ApplicationConnectorAccountRecipientId == link.Id).ToListAsync(cancellationToken);
        var verifiedAbsences = await ReadCurrentRecipientAbsenceEvidenceAsync(link, account,
            link.AccountTechnicalConnection, link.BusinessApplicationConnector, recorded, cancellationToken);
        roles.UnionWith(recorded.RoleIds.Where(id => !verifiedAbsences.ContainsKey((id, null))
            || previousTasks.Any(x => x.TechnicalRoleId == id && ActiveTaskStatuses.Contains(x.Status))));
        permissions.UnionWith(recorded.PermissionIds.Where(id => !verifiedAbsences.ContainsKey((null, id))
            || previousTasks.Any(x => x.TechnicalPermissionId == id && ActiveTaskStatuses.Contains(x.Status))));
        var roleIds = roles.Order().ToArray();
        var permissionIds = permissions.Order().ToArray();
        if (await _db.TechnicalRoles.IgnoreQueryFilters().CountAsync(x => roleIds.Contains(x.Id) && !x.IsDeleted
                && x.BusinessApplicationId == applicationId && x.ConnectorId == connectorId
                && x.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement, cancellationToken) != roleIds.Length
            || await _db.TechnicalPermissions.IgnoreQueryFilters().CountAsync(x => permissionIds.Contains(x.Id) && !x.IsDeleted
                && x.BusinessApplicationId == applicationId && x.ConnectorId == connectorId, cancellationToken) != permissionIds.Length)
            throw new InvalidOperationException("El historial del receptor contiene destinos eliminados o modificados que no pueden retirarse con su autoridad original.");
        var unresolvedRevokes = previousTasks.Where(x =>
            (x.Status == AccessRemediationStatuses.Failed || x.Status == AccessRemediationStatuses.Cancelled)
            && x.RemediationType.EndsWith("Revoke", StringComparison.Ordinal)
            && !previousTasks.Any(y => y.Id > x.Id && y.TechnicalRoleId == x.TechnicalRoleId
                && y.TechnicalPermissionId == x.TechnicalPermissionId && y.Status == AccessRemediationStatuses.Verified
                && !y.IsDryRunOnly && y.VerifiedAt.HasValue)).ToArray();
        if (unresolvedRevokes.Any(x => x.Status == AccessRemediationStatuses.Failed)
            || await CancelledRetirementRevocationsHavePossibleEffectsAsync(unresolvedRevokes, cancellationToken))
            throw new InvalidOperationException("Existe una revocación fallida pendiente o cancelada con efecto externo posible o desconocido. Debe resolverse esa operación antes de iniciar otro retiro.");
        var identity = link.AccountTechnicalConnection;
        var stableIdentity = identity.ResolutionStatus is AccountTechnicalConnectionResolutionStatuses.Verified or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified
            && !string.IsNullOrWhiteSpace(identity.ExternalAccountId)
            && !string.IsNullOrWhiteSpace(identity.ExternalAccountIdType);
        var naturalIdentity = identity.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified
            && string.IsNullOrWhiteSpace(identity.ExternalAccountId)
            && !string.IsNullOrWhiteSpace(identity.ObservedAccountName);
        if (roleIds.Length + permissionIds.Length > 0 && !stableIdentity && !naturalIdentity)
            throw new InvalidOperationException("La identidad externa de la Cuenta receptora no está resuelta de forma verificable. Resuelva su identidad antes de solicitar el retiro.");
        await EnsureRetirementResourcesAreExclusiveAsync(_db, link, roleIds, permissionIds, cancellationToken);

        var snapshot = new RecipientRetirementSnapshot(DateTimeOffset.UtcNow, person.Id, account.Id,
            link.AccountTechnicalConnectionId, link.BusinessApplicationConnectorId, applicationId, connectorId,
            link.AccountTechnicalConnection.TechnicalConnectionId, account.Username, account.Domain ?? "",
            link.AccountTechnicalConnection.ExternalAccountId ?? "",
            link.AccountTechnicalConnection.ExternalAccountIdType ?? "",
            link.AccountTechnicalConnection.ExternalScope ?? "",
            roleIds, permissionIds, [], identity.ResolutionStatus, identity.ObservedAccountName ?? "");
        link.Status = RecipientRetirementSnapshot.Retiring;
        link.RetirementSnapshotJson = JsonSerializer.Serialize(snapshot);
        await _db.SaveChangesAsync(cancellationToken);
        var scope = new ResolvedReconciliationScope(roleIds, permissionIds);
        await GenerateTasksAsync(person, account, link, reason, cancellationToken,
            reconciliationScope: scope, removalCandidates: scope, reasonContext: reasonContext, originExecutionQueueItemId: originExecutionQueueItemId);
        var tasks = await _db.AccessRemediationTasks.IgnoreQueryFilters().Where(x => !x.IsDeleted
            && x.ApplicationConnectorAccountRecipientId == link.Id && ActiveTaskStatuses.Contains(x.Status)
            && ((x.RemediationType == "GovernedRoleRevoke" && roleIds.Contains(x.TechnicalRoleId ?? 0))
                || (x.RemediationType == "GovernedPermissionRevoke" && permissionIds.Contains(x.TechnicalPermissionId ?? 0))))
            .ToListAsync(cancellationToken);
        if (tasks.Count != roleIds.Length + permissionIds.Length
            || tasks.Select(x => x.TechnicalRoleId).Where(x => x.HasValue).Distinct().Count() != roleIds.Length
            || tasks.Select(x => x.TechnicalPermissionId).Where(x => x.HasValue).Distinct().Count() != permissionIds.Length)
            throw new InvalidOperationException("No se registraron todas las revocaciones del retiro. El receptor conserva su estado anterior.");
        snapshot = snapshot with { TaskIds = tasks.Select(x => x.Id).Order().ToArray() };
        link.RetirementSnapshotJson = JsonSerializer.Serialize(snapshot);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("ApplicationConnectorAccountRecipientRetirementRequested",
            nameof(ApplicationConnectorAccountRecipient), account.PublicId,
            newValues: new { personId = person.PublicId, roleCount = roleIds.Length, permissionCount = permissionIds.Length,
                taskIds = tasks.Select(x => x.PublicId).ToArray(), state = link.Status,
                verifiedAbsenceEvidenceIds = verifiedAbsences.Values.Distinct().Order().ToArray() }, justification: reason,
            cancellationToken: cancellationToken, module: "IAM", category: "Gobierno de accesos",
            message: "Retiro del receptor registrado; la ausencia física requiere verificación de sus destinos.");
        await TryCompleteRetirementAsync(link, account, cancellationToken);
    }

    private async Task<bool> CancelledRetirementRevocationsHavePossibleEffectsAsync(
        AccessRemediationTask[] tasks, CancellationToken cancellationToken)
    {
        if (tasks.Length == 0) return false;
        if (tasks.Any(x => (!x.IsDryRunOnly && x.ExecutedAt.HasValue
                && !AccessRemediationExecutionPolicy.HasConfirmedNoExternalEffects(x.ResultSummary))
            || AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(0, x.ResultSummary)))
            return true;
        var taskIds = tasks.Select(x => x.Id).ToArray();
        // La cancelación conserva ejecuciones históricas, incluso las dadas de baja.
        var frontier = await ExecutionQueueDependencyQuery.ReadCommitted(_db).IgnoreQueryFilters()
            .Where(x => x.EntityType == nameof(AccessRemediationTask) && taskIds.Contains(x.EntityId ?? 0))
            .ToListAsync(cancellationToken);
        var visited = frontier.Select(x => x.Id).ToHashSet();
        for (var depth = 0; frontier.Count > 0; depth++)
        {
            if (depth >= 32 || visited.Count > 512) return true;
            if (frontier.Any(x =>
                (x.JobType is ExecutionQueueTypes.AccessRemediationExecution
                    or ExecutionQueueTypes.GrantPermission or ExecutionQueueTypes.RevokePermission)
                && (x.Status == ExecutionQueueStatuses.Running
                    || AccessRemediationExecutionPolicy.HasUnresolvedExternalEffect(x.Attempts, x.ResultJson))))
                return true;
            var parentIds = frontier.Select(x => x.Id).ToArray();
            frontier = await ExecutionQueueDependencyQuery.ReadCommitted(_db).IgnoreQueryFilters()
                .Where(x => x.ParentExecutionQueueItemId.HasValue && parentIds.Contains(x.ParentExecutionQueueItemId.Value))
                .ToListAsync(cancellationToken);
            if (frontier.Any(x => !visited.Add(x.Id))) return true;
        }
        return false;
    }

    internal static async Task EnsureRetirementResourcesAreExclusiveAsync(SATAxis.Infrastructure.Data.SataxisDbContext db, ApplicationConnectorAccountRecipient link,
        long[] roleIds, long[] permissionIds, CancellationToken cancellationToken)
    {
        var resources = await db.TechnicalRoles.IgnoreQueryFilters()
            .Where(x => roleIds.Contains(x.Id) && x.TechnicalAccessResourceId.HasValue)
            .Select(x => x.TechnicalAccessResourceId!.Value).ToListAsync(cancellationToken);
        resources.AddRange(await db.TechnicalPermissions.IgnoreQueryFilters()
            .Where(x => permissionIds.Contains(x.Id))
            .Select(x => x.TechnicalAccessResourceId).ToArrayAsync(cancellationToken));
        if (resources.Count == 0) return;
        var retirementResources = await db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            .Where(x => resources.Contains(x.Id)).ToArrayAsync(cancellationToken);
        var identity = await db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .Include(x => x.TechnicalConnection)
            .Where(x => x.Id == link.AccountTechnicalConnectionId)
            .SingleAsync(cancellationToken);
        var connectionType = identity.TechnicalConnection!.Type;
        var isDirectory = connectionType.Equals(TechnicalConnectionTypes.ActiveDirectoryLdap, StringComparison.OrdinalIgnoreCase);
        var otherTargets = await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Id != link.Id
                && (x.AccountTechnicalConnectionId == link.AccountTechnicalConnectionId
                    || (x.AccountTechnicalConnection.TechnicalConnectionId == identity.TechnicalConnectionId
                        && x.AccountTechnicalConnection.ExternalScope == identity.ExternalScope
                        && x.AccountTechnicalConnection.ExternalAccountIdType == identity.ExternalAccountIdType
                        && identity.ExternalAccountId != null && identity.ExternalAccountId != ""
                        && x.AccountTechnicalConnection.ExternalAccountId == identity.ExternalAccountId))
                && ActiveEntityStatuses.Contains(x.Status))
            .Select(x => new { x.BusinessApplicationConnector.BusinessApplicationId, x.BusinessApplicationConnector.ConnectorId })
            .ToArrayAsync(cancellationToken);
        foreach (var target in otherTargets)
        {
            var otherResourceIds = await db.TechnicalRoles.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.BusinessApplicationId == target.BusinessApplicationId
                    && x.ConnectorId == target.ConnectorId && x.TechnicalAccessResourceId.HasValue)
                .Select(x => x.TechnicalAccessResourceId!.Value).ToListAsync(cancellationToken);
            otherResourceIds.AddRange(await db.TechnicalPermissions.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.BusinessApplicationId == target.BusinessApplicationId && x.ConnectorId == target.ConnectorId)
                .Select(x => x.TechnicalAccessResourceId).ToArrayAsync(cancellationToken));
            var otherResources = await db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
                .Where(x => otherResourceIds.Contains(x.Id)).ToArrayAsync(cancellationToken);
            foreach (var left in retirementResources)
            foreach (var right in otherResources)
            {
                if (!isDirectory && !string.IsNullOrWhiteSpace(left.ExternalScope) && !string.IsNullOrWhiteSpace(right.ExternalScope)
                    && !string.Equals(left.ExternalScope.Trim(), right.ExternalScope.Trim(), StringComparison.OrdinalIgnoreCase))
                    continue;
                var leftReferences = RetirementResourceReferences(left, isDirectory);
                var rightReferences = RetirementResourceReferences(right, isDirectory);
                if (left.Id == right.Id || leftReferences.Intersect(rightReferences, StringComparer.OrdinalIgnoreCase).Any())
                    throw new InvalidOperationException("El receptor comparte destinos físicos con otra Aplicación de la misma Cuenta. Debe resolverse ese alcance compartido antes de retirarlo.");
                if (leftReferences.Length == 0 || rightReferences.Length == 0
                    || (isDirectory && !HaveDistinctStableDirectoryIdentities(leftReferences, rightReferences)))
                    throw new InvalidOperationException("No se puede descartar que el receptor comparta un destino físico con otra Aplicación. Resuelva las identidades de los recursos mediante el Conector antes de solicitar el retiro.");
            }
        }
    }

    private static string[] RetirementResourceReferences(TechnicalAccessResource resource, bool isDirectory)
        => new[] { resource.ExternalReference, resource.ResolvedExternalReference, isDirectory ? resource.ResolvedResourcePath : null }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => Guid.TryParse(x!.Trim(), out var guid) ? guid.ToString("D") : x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private static bool HaveDistinctStableDirectoryIdentities(string[] left, string[] right)
    {
        // DN, nombre, SID y GUID pueden ser alias del mismo objeto. Sólo comparar claves del mismo tipo acredita diferencia.
        var leftGuids = left.Where(x => Guid.TryParse(x, out _)).ToArray();
        var rightGuids = right.Where(x => Guid.TryParse(x, out _)).ToArray();
        if (leftGuids.Length > 0 && rightGuids.Length > 0)
            return !leftGuids.Intersect(rightGuids, StringComparer.OrdinalIgnoreCase).Any();
        var leftSids = left.Select(StableDirectorySid).Where(x => x is not null).ToArray();
        var rightSids = right.Select(StableDirectorySid).Where(x => x is not null).ToArray();
        return leftSids.Length > 0 && rightSids.Length > 0
               && !leftSids.Intersect(rightSids, StringComparer.OrdinalIgnoreCase).Any();
    }

    private static string? StableDirectorySid(string value)
    {
        if (!OperatingSystem.IsWindows() || !value.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)) return null;
        try { return new System.Security.Principal.SecurityIdentifier(value).Value; }
        catch (ArgumentException) { return null; }
    }

    public async Task CompleteRetirementByInternalIdAsync(long internalRemediationTaskId,
        CancellationToken cancellationToken = default)
    {
        var task = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == internalRemediationTaskId, cancellationToken);
        if (task?.ApplicationConnectorAccountRecipientId is not { } recipientId) return;
        if (task.Status == AccessRemediationStatuses.Verified && !task.IsDryRunOnly
            && (task.RemediationType is "GovernedRoleRevoke" or "GovernedPermissionRevoke"
                or "GovernedApplicationConnectorAccountRecipientSynchronization" or AccessRemediationTypes.RecipientClosureVerification)
            && await TryCloseUnusedRecipientAsync(recipientId, cancellationToken)) return;
        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var link = await _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
                .Include(x => x.AccountTechnicalConnection)
                .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == recipientId
                    && x.Status == RecipientRetirementSnapshot.Retiring, ct);
            if (link is null) return;
            var account = await _db.Accounts.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == task.AccountId, ct);
            if (account is null) return;
            await TryCompleteRetirementAsync(link, account, ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task TryCompleteRetirementAsync(ApplicationConnectorAccountRecipient link, Account account,
        CancellationToken cancellationToken)
    {
        var snapshot = RecipientRetirementSnapshot.Read(link.RetirementSnapshotJson);
        if (snapshot is null || link.IsDeleted || link.Status != RecipientRetirementSnapshot.Retiring
            || snapshot.PersonId != account.PersonId || snapshot.AccountId != account.Id
            || snapshot.PersonId != link.PersonId || snapshot.AccountTechnicalConnectionId != link.AccountTechnicalConnectionId
            || snapshot.BusinessApplicationConnectorId != link.BusinessApplicationConnectorId) return;
        var tasks = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .Where(x => snapshot.TaskIds.Contains(x.Id)).ToArrayAsync(cancellationToken);
        if (tasks.Length != snapshot.RoleIds.Length + snapshot.PermissionIds.Length
            || tasks.Length != snapshot.TaskIds.Length
            || tasks.Any(x => x.IsDeleted || !snapshot.Authorizes(link, account, x)
                || x.Status != AccessRemediationStatuses.Verified || x.IsDryRunOnly
                || !x.VerifiedAt.HasValue || x.VerifiedAt < snapshot.RequestedAt)) return;
        if (await _db.AccessRemediationTasks.IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
            && x.ApplicationConnectorAccountRecipientId == link.Id && ActiveTaskStatuses.Contains(x.Status), cancellationToken)) return;
        var rolesVerified = await _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => !x.IsDeleted && x.AccountId == account.Id && x.ApplicationConnectorAccountRecipientId == link.Id
                && snapshot.RoleIds.Contains(x.TechnicalRoleId) && x.ObservedState == TechnicalAccessAssignmentStates.Absent
                && x.LastVerifiedAt >= snapshot.RequestedAt && x.LastObservedAt >= snapshot.RequestedAt, cancellationToken);
        var permissionsVerified = await _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
            .CountAsync(x => !x.IsDeleted && x.AccountId == account.Id && x.ApplicationConnectorAccountRecipientId == link.Id
                && snapshot.PermissionIds.Contains(x.TechnicalPermissionId) && x.ObservedState == TechnicalAccessAssignmentStates.Absent
                && x.LastVerifiedAt >= snapshot.RequestedAt && x.LastObservedAt >= snapshot.RequestedAt, cancellationToken);
        if (rolesVerified != snapshot.RoleIds.Length || permissionsVerified != snapshot.PermissionIds.Length) return;
        link.Status = "Inactive";
        link.IsDeleted = true;
        link.DeletedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("ApplicationConnectorAccountRecipientRetired", nameof(ApplicationConnectorAccountRecipient),
            account.PublicId, newValues: new { targetCount = tasks.Length, taskIds = tasks.Select(x => x.PublicId).ToArray(),
                physicalCoverage = tasks.Length == 0 ? "NoManagedTargets" : "VerifiedManagedTargets" },
            cancellationToken: cancellationToken, module: "IAM", category: "Gobierno de accesos",
            message: tasks.Length == 0
                ? "Vínculo retirado sin destinos administrados; los accesos externos no fueron evaluados."
                : "Vínculo retirado después de verificar la ausencia de todos los destinos incluidos en su retiro.");
    }

    private async Task<RecipientRetirementResult?> BuildRetirementResultAsync(ApplicationConnectorAccountRecipient link,
        CancellationToken cancellationToken)
    {
        var snapshot = RecipientRetirementSnapshot.Read(link.RetirementSnapshotJson);
        if (snapshot is null) return null;
        var tasks = await _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters()
            .Where(x => snapshot.TaskIds.Contains(x.Id)).ToArrayAsync(cancellationToken);
        var verified = tasks.Count(x => !x.IsDeleted && x.Status == AccessRemediationStatuses.Verified
            && !x.IsDryRunOnly && x.VerifiedAt >= snapshot.RequestedAt);
        var completed = link.IsDeleted && link.Status == "Inactive";
        var count = snapshot.RoleIds.Length + snapshot.PermissionIds.Length;
        return new(completed ? "Completed" : "Retiring",
            completed ? count == 0 ? "NoManagedTargets" : "VerifiedManagedTargets" : "PendingVerification",
            count, verified,
            completed ? count == 0
                ? "Vínculo retirado sin destinos administrados. No se evaluaron los accesos externos de la Cuenta."
                : "Retiro finalizado con ausencia verificada de los destinos incluidos."
                : "Retiro en curso. El receptor conserva su autoridad hasta verificar todos sus destinos; no admite nuevos otorgamientos.",
            tasks.OrderBy(x => x.Id).Select(x => x.PublicId).ToArray());
    }
}
