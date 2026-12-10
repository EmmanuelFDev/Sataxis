using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private async Task<bool> AccountModelNeedsContinuationAsync(Account account, AccountModelSnapshot before,
        AccountModelSnapshot after, CancellationToken ct)
    {
        if (before.Status != after.Status || after.Recipients.Any(row => !before.Recipients.Any(previous => previous.RelationshipId == row.RelationshipId)))
            return true;
        var removedIds = before.Recipients.Where(row => !after.Recipients.Any(proposed => proposed.RelationshipId == row.RelationshipId))
            .Select(row => row.Id).ToArray();
        if (removedIds.Length == 0) return false;
        var calculation = await _effectiveAccess.CalculateAsync(before.PersonInternalId, DateTimeOffset.UtcNow, ct)
            ?? throw new InvalidOperationException("No se pudo determinar el alcance del retiro de receptores.");
        var links = await _db.ApplicationConnectorAccountRecipients.Include(row => row.BusinessApplicationConnector)
            .Include(row => row.AccountTechnicalConnection).Where(row => removedIds.Contains(row.Id) && !row.IsDeleted).ToArrayAsync(ct);
        if (links.Length != removedIds.Length) throw new InvalidOperationException("Los receptores de la Cuenta cambiaron antes de aplicar su retiro.");
        foreach (var link in links)
        {
            var pair = link.BusinessApplicationConnector;
            var expected = await ResolveExpectedPhysicalAccessForConnectorAsync(calculation, pair.BusinessApplicationId,
                account.TechnicalPlatformId, pair.ConnectorId, account.Id, TechnicalPermissionOperationTypes.Grant, ct);
            if (expected.HasTargets) return true;
            var recorded = await ResolveRecordedRecipientAccessAsync(link, account, pair.BusinessApplicationId, pair.ConnectorId, ct);
            if (recorded is null) return true;
            var absences = await ReadCurrentRecipientAbsenceEvidenceAsync(link, account, link.AccountTechnicalConnection, pair, recorded, ct);
            if (recorded.RoleIds.Any(id => !absences.ContainsKey((id, null)))
                || recorded.PermissionIds.Any(id => !absences.ContainsKey((null, id)))
                || await _db.AccessRemediationTasks.AnyAsync(row => !row.IsDeleted
                    && row.ApplicationConnectorAccountRecipientId == link.Id && ActiveTaskStatuses.Contains(row.Status), ct)) return true;
        }
        return false;
    }

    private async Task<long?> AccountAssignmentAccessOriginAsync(long? taskId, CancellationToken ct)
    {
        if (!taskId.HasValue) return null;
        var task = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [taskId.Value]).AsNoTracking().SingleAsync(ct);
        using var payload = System.Text.Json.JsonDocument.Parse(task.PayloadJson);
        if (task.EntityType == nameof(Person) && payload.RootElement.TryGetProperty("operationVariant", out var variant)
            && variant.GetString() == AccountCreationVariant && await ModelReconciliationCheckpointReader.ReadAsync(_db, task, ct) is null)
            return null;
        return taskId;
    }

    private async Task<(ResolvedReconciliationScope? Affected, ResolvedReconciliationScope? Removed)> AccountModelWorkScopeAsync(
        long? taskId, long personId, CancellationToken ct)
    {
        if (!taskId.HasValue) return (null, null);
        var scope = await new PolicyAccessReconciliationExecutionScopeService(_db).ReadOriginScopeAsync(taskId.Value, personId, ct);
        if (scope is null) return (null, null);
        var affected = new ResolvedReconciliationScope(scope.TechnicalRoleIds.ToArray(), scope.TechnicalPermissionIds.ToArray(),
            scope.GrantTechnicalRoleIds, scope.GrantTechnicalPermissionIds);
        var removed = scope.ReconcileRemovedTargets
            ? new ResolvedReconciliationScope((scope.RemovedTechnicalRoleIds ?? scope.TechnicalRoleIds).ToArray(),
                (scope.RemovedTechnicalPermissionIds ?? scope.TechnicalPermissionIds).ToArray()) : new([], []);
        return (affected, removed);
    }

    private async Task CaptureAccountModelAccessScopeAsync(Account account, AccountModelSnapshot before, AccountModelSnapshot after,
        long taskId, CancellationToken ct)
    {
        var snapshot = await _db.AccessChangeEntitySnapshots.SingleAsync(row => row.ExecutionQueueItemId == taskId && !row.IsDeleted, ct);
        var scope = await ReadAccountModelAccessScopeAsync(account, before, after, ct);
        snapshot.ApplicationCheckpointJson = await TemporalAccessDestinationBinding.CaptureResultAsync(_db,
            new PolicyAccessReconciliationCheckpoint(nameof(Account), account.Id,
                new Dictionary<long, PolicyAccessReconciliationScope> { [before.PersonInternalId] = scope })
                .Write(snapshot.ApplicationCheckpointJson ?? "{}"), ct);
        await _db.SaveChangesAsync(ct);
    }

    private async Task<PolicyAccessReconciliationScope> ReadAccountModelAccessScopeAsync(Account account, AccountModelSnapshot before,
        AccountModelSnapshot after, CancellationToken ct)
    {
        if (!AccountModelOperations(before, after).Any(operation => operation is ExecutionOperationTypes.Activate
                or ExecutionOperationTypes.Deactivate or ExecutionOperationTypes.UpdateConnectors))
            return PolicyAccessReconciliationScope.Empty with { AccountIds = [account.Id], GrantTechnicalRoleIds = [], GrantTechnicalPermissionIds = [] };
        var relationshipIds = before.Recipients.Concat(after.Recipients).Select(row => row.RelationshipId).Distinct().ToArray();
        var pairs = await _db.BusinessApplicationConnectors.Include(pair => pair.Connector).ThenInclude(connector => connector.TechnicalConnection)
            .Where(pair => relationshipIds.Contains(pair.Id) && !pair.IsDeleted).ToArrayAsync(ct);
        if (pairs.Length != relationshipIds.Length || pairs.Any(pair => pair.Connector.TechnicalConnection.TechnicalPlatformId != account.TechnicalPlatformId))
            throw new InvalidOperationException("No se pudo congelar el alcance de los receptores de Cuenta.");
        var calculation = await _effectiveAccess.CalculateAsync(before.PersonInternalId, DateTimeOffset.UtcNow, ct)
            ?? throw new InvalidOperationException("No se pudo congelar el acceso esperado de la Cuenta.");
        var roles = new HashSet<long>(); var permissions = new HashSet<long>();
        var grants = new HashSet<long>(); var permissionGrants = new HashSet<long>();
        foreach (var pair in pairs)
        {
            var expected = await ResolveExpectedPhysicalAccessForConnectorAsync(calculation, pair.BusinessApplicationId,
                account.TechnicalPlatformId, pair.ConnectorId, account.Id, TechnicalPermissionOperationTypes.Grant, ct);
            roles.UnionWith(expected.Roles.Keys); permissions.UnionWith(expected.Permissions.Keys);
            if (after.Status == "Active" && after.Recipients.Any(row => row.RelationshipId == pair.Id && ActiveEntityStatuses.Contains(row.Status) && !row.PrepareOnly))
            { grants.UnionWith(expected.Roles.Keys); permissionGrants.UnionWith(expected.Permissions.Keys); }
            roles.UnionWith(await (from assignment in _db.AccountTechnicalRoleAssignments.IgnoreQueryFilters()
                join role in _db.TechnicalRoles.IgnoreQueryFilters() on assignment.TechnicalRoleId equals role.Id
                where !assignment.IsDeleted && assignment.AccountId == account.Id && !role.IsDeleted
                    && assignment.ObservedState == TechnicalAccessAssignmentStates.Present
                    && role.BusinessApplicationId == pair.BusinessApplicationId && role.ConnectorId == pair.ConnectorId
                select role.Id).ToArrayAsync(ct));
            permissions.UnionWith(await (from assignment in _db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters()
                join permission in _db.TechnicalPermissions.IgnoreQueryFilters() on assignment.TechnicalPermissionId equals permission.Id
                where !assignment.IsDeleted && assignment.AccountId == account.Id && !permission.IsDeleted
                    && assignment.ObservedState == TechnicalAccessAssignmentStates.Present
                    && permission.BusinessApplicationId == pair.BusinessApplicationId && permission.ConnectorId == pair.ConnectorId
                select permission.Id).ToArrayAsync(ct));
            var recipients = await _db.ApplicationConnectorAccountRecipients.Include(row => row.BusinessApplicationConnector)
                .Include(row => row.AccountTechnicalConnection).Where(row => !row.IsDeleted && row.BusinessApplicationConnectorId == pair.Id
                    && row.AccountTechnicalConnection.AccountId == account.Id).ToArrayAsync(ct);
            foreach (var recipient in recipients)
                if (await ResolveRecordedRecipientAccessAsync(recipient, account, pair.BusinessApplicationId, pair.ConnectorId, ct) is { } recorded)
                { roles.UnionWith(recorded.RoleIds); permissions.UnionWith(recorded.PermissionIds); }
        }
        return await new PolicyAccessReconciliationScopeMaterializer(_db).MaterializeAsync(new([], roles.ToArray(), permissions.ToArray(),
            ReconcileRemovedTargets: true, AccountIds: [account.Id], RemovedTechnicalRoleIds: roles.ToArray(),
            RemovedTechnicalPermissionIds: permissions.ToArray(), GrantTechnicalRoleIds: grants.ToArray(), GrantTechnicalPermissionIds: permissionGrants.ToArray()), ct);
    }
}
