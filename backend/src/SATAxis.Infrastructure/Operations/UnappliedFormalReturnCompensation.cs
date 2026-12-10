using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class UnappliedFormalReturnCompensation
{
    internal sealed record UnappliedReturnAccess(long[] RoleIds, long[] PermissionIds, long SourceExecutionQueueItemId)
    {
        internal PolicyAccessReconciliationScope WithoutCompensation(PolicyAccessReconciliationScope scope) => scope with
        {
            RemovedTechnicalRoleIds = (scope.RemovedTechnicalRoleIds ?? []).Except(RoleIds).ToArray(),
            RemovedTechnicalPermissionIds = (scope.RemovedTechnicalPermissionIds ?? []).Except(PermissionIds).ToArray()
        };
    }
    private sealed record ReturnAccessEnvelope(long MovementId, long PreviousAssignmentId, bool IsReturn);

    // Una compensación no crea una receptora para deshacer un otorgamiento que nunca se despachó.
    // Esta prueba causal no afirma ausencia física ni habilita bajas sobre Cuentas sin receptora.
    internal static async Task<UnappliedReturnAccess?> ReadAsync(SataxisDbContext db, long personId,
        ExecutionQueueItem? origin, PolicyAccessReconciliationScope? scope, CancellationToken ct)
    {
        if (origin is not { JobType: ExecutionQueueTypes.AccessModelReconciliation,
                EntityType: nameof(PersonOrganizationalAssignment), EntityId: > 0,
                RequestSource: FormalLogicalAccountCause.FormalLifecycleSource } || scope is null)
            return null;
        ReturnAccessEnvelope? envelope;
        try { envelope = JsonSerializer.Deserialize<ReturnAccessEnvelope>(origin.PayloadJson, new JsonSerializerOptions(JsonSerializerDefaults.Web)); }
        catch (JsonException) { return null; }
        if (envelope is not { IsReturn: true, MovementId: > 0, PreviousAssignmentId: > 0 }) return null;
        var movement = await db.PersonOrganizationalMovements.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(row => row.Id == envelope.MovementId && row.PersonId == personId && !row.IsDeleted
                && row.TargetAssignmentId == envelope.PreviousAssignmentId && row.ReturnAssignmentId == origin.EntityId
                && (row.CompensatedAt != null || row.RequestedReturnAt != null && row.RequestedReturnAt <= DateTimeOffset.UtcNow)
                && row.CancelledAt == null, ct);
        if (movement is null || !await db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
                .AnyAsync(row => row.Id == origin.EntityId && row.PersonId == personId && !row.IsDeleted
                    && row.ValidFrom <= DateTimeOffset.UtcNow && row.ContinuationOfAssignmentId == movement.SourceAssignmentId, ct)) return null;
        var sources = await db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(row => !row.IsDeleted && row.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && row.EntityType == nameof(PersonOrganizationalAssignment) && row.EntityId == movement.TargetAssignmentId
                && row.ParentExecutionQueueItemId == movement.PreparationQueueItemId
                && row.RequestSource == FormalLogicalAccountCause.FormalLifecycleSource).ToArrayAsync(ct);
        if (sources.Length != 1 || sources[0].Status != ExecutionQueueStatuses.Completed) return null;
        var source = sources[0];
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(source.ResultJson);
        if (checkpoint is null || checkpoint.EntityType != source.EntityType || checkpoint.EntityId != movement.TargetAssignmentId
            || !checkpoint.PersonScopes.TryGetValue(personId, out var before)
            || before.GrantTechnicalRoleIds is null || before.GrantTechnicalPermissionIds is null) return null;
        var evaluations = await db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(row => !row.IsDeleted && row.ParentExecutionQueueItemId == source.Id
                && row.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation
                && row.EntityType == nameof(Person) && row.EntityId == personId).ToArrayAsync(ct);
        if (evaluations.Length != 1 || evaluations[0].Status is not (ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled
            or ExecutionQueueStatuses.Completed)) return null;
        try
        {
            var result = JsonNode.Parse(evaluations[0].ResultJson)?["reconciliation"];
            var outcome = result?["Outcome"]?.GetValue<string>();
            var pendingWithoutEffects = evaluations[0].Status == ExecutionQueueStatuses.Completed && outcome == "PendingAccountResolution";
            var stoppedWithoutEffects = evaluations[0].Status is ExecutionQueueStatuses.Failed or ExecutionQueueStatuses.Cancelled
                && outcome == "NeedsAttention";
            if (!pendingWithoutEffects && !stoppedWithoutEffects
                || result?["GeneratedTasks"]?.GetValue<int>() != 0 || result["GeneratedIdentityTasks"]?.GetValue<int>() != 0) return null;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException) { return null; }
        if (await db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters().AnyAsync(row => !row.IsDeleted
                && row.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement
                && row.EntityType == nameof(PersonOrganizationalAssignment) && row.EntityId == movement.TargetAssignmentId
                && row.Status != ExecutionQueueStatuses.Completed && row.Status != ExecutionQueueStatuses.Cancelled
                && row.Status != ExecutionQueueStatuses.Failed, ct)) return null;

        var roles = before.GrantTechnicalRoleIds.Intersect(scope.RemovedTechnicalRoleIds ?? [])
            .Except(scope.GrantTechnicalRoleIds ?? scope.TechnicalRoleIds).ToArray();
        var permissions = before.GrantTechnicalPermissionIds.Intersect(scope.RemovedTechnicalPermissionIds ?? [])
            .Except(scope.GrantTechnicalPermissionIds ?? scope.TechnicalPermissionIds).ToArray();
        if (roles.Length + permissions.Length == 0) return null;
        await TemporalAccessDestinationBinding.RequireUnchangedAsync(db, source.ResultJson, before, ct, "compensación de la ida no despachada");
        var destinations = await db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters().Where(row => roles.Contains(row.Id))
            .Select(row => new { RoleId = (long?)row.Id, PermissionId = (long?)null, row.BusinessApplicationId, row.ConnectorId }).ToListAsync(ct);
        destinations.AddRange(await db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters().Where(row => permissions.Contains(row.Id))
            .Select(row => new { RoleId = (long?)null, PermissionId = (long?)row.Id, BusinessApplicationId = (long?)row.BusinessApplicationId, ConnectorId = (long?)row.ConnectorId }).ToListAsync(ct));
        var skippedRoles = new List<long>();
        var skippedPermissions = new List<long>();
        var currentAccounts = await db.Accounts.AsNoTracking().IgnoreQueryFilters().Where(row => row.PersonId == personId)
            .Select(row => row.Id).ToArrayAsync(ct);
        var historicalAccounts = currentAccounts.Union(before.AccountIds ?? []).ToArray();
        foreach (var destination in destinations)
        {
            if (destination.BusinessApplicationId is not long appId || destination.ConnectorId is not long connectorId) continue;
            // La historia retirada también impide usar esta excepción. No basta con no tener receptor activo.
            if (await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().AnyAsync(row => row.PersonId == personId
                    && row.BusinessApplicationConnector.BusinessApplicationId == appId
                    && row.BusinessApplicationConnector.ConnectorId == connectorId, ct)) continue;
            if (await db.AccountTechnicalRoleAssignments.IgnoreQueryFilters().AnyAsync(assignment =>
                    historicalAccounts.Contains(assignment.AccountId) && assignment.TechnicalRoleId == destination.RoleId, ct)
                || await db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters().AnyAsync(assignment =>
                    historicalAccounts.Contains(assignment.AccountId) && assignment.TechnicalPermissionId == destination.PermissionId, ct)
                || await db.AccessRemediationTasks.IgnoreQueryFilters().AnyAsync(task =>
                    (task.PersonId == personId || task.AccountId.HasValue && historicalAccounts.Contains(task.AccountId.Value))
                    && (destination.RoleId != null && task.TechnicalRoleId == destination.RoleId
                        || destination.PermissionId != null && task.TechnicalPermissionId == destination.PermissionId), ct)) continue;
            if (destination.RoleId is long roleId) skippedRoles.Add(roleId);
            if (destination.PermissionId is long permissionId) skippedPermissions.Add(permissionId);
        }
        return skippedRoles.Count + skippedPermissions.Count == 0 ? null : new(skippedRoles.ToArray(), skippedPermissions.ToArray(), source.Id);
    }
}
