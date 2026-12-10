using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Separa membresías directas cuyos recursos y relaciones se probaron independientes.</summary>
internal static class FormalDirectPermissionPartition
{
    internal static async Task<long[]> CaptureAsync(SataxisDbContext db, PolicyAccessReconciliationCheckpoint checkpoint, CancellationToken ct)
    {
        if (checkpoint.EntityType != nameof(PersonOrganizationalAssignment) || checkpoint.PersonScopes.Count != 1)
            return [];
        var scope = checkpoint.PersonScopes.Values.Single();
        var destinations = await ReadIndependentDestinationsAsync(db, scope, ct);
        return destinations.Length > 1 ? destinations.Select(target => target.PermissionId).Order().ToArray() : [];
    }

    internal static async Task<Dictionary<(long ApplicationId, long ConnectorId), PolicyAccessReconciliationScope>?> ReadAsync(
        SataxisDbContext db, ExecutionQueueItem? origin, PolicyAccessReconciliationScope? scope, CancellationToken ct)
    {
        if (scope is null || origin is null || !FormalLogicalAccountCause.Supports(origin)) return null;
        var captured = PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson)?.IndependentFormalPermissionIds;
        if (captured is null || scope.TechnicalPermissionIds.Except(captured).Any()) return null;
        var targets = await ReadIndependentDestinationsAsync(db, scope, ct);
        if (targets.Length == 0) return null;
        var groups = targets.GroupBy(target => (target.ApplicationId, target.ConnectorId)).ToArray();
        if (groups.Length < 2) return null;
        await TemporalAccessDestinationBinding.RequireUnchangedAsync(db, origin.ResultJson, scope, ct, "reconciliación formal por destino");
        return groups.ToDictionary(group => group.Key, group =>
        {
            var permissions = group.Select(target => target.PermissionId).Order().ToArray();
            return scope with
            {
                TechnicalPermissionIds = permissions,
                GrantTechnicalPermissionIds = permissions.Intersect(scope.GrantTechnicalPermissionIds!).ToArray(),
                RemovedTechnicalPermissionIds = permissions.Intersect(scope.RemovedTechnicalPermissionIds ?? []).ToArray()
            };
        });
    }

    internal static async Task<bool> WasUsedAsync(SataxisDbContext db, ExecutionQueueItem origin, CancellationToken ct)
    {
        if (!FormalLogicalAccountCause.Supports(origin)) return false;
        var registrations = await ExecutionQueueDependencyQuery.ReadCommittedForParents(db, [origin.Id])
            .AsNoTracking().Where(item => !item.IsDeleted && item.JobType == ExecutionQueueTypes.LogicalAccountRequirement
                && item.RequestSource == FormalLogicalAccountCause.RegistrationSource).ToArrayAsync(ct);
        return registrations.Any(item => FormalLogicalAccountCause.Read(item).Partitioned);
    }

    private static async Task<Destination[]> ReadIndependentDestinationsAsync(
        SataxisDbContext db, PolicyAccessReconciliationScope scope, CancellationToken ct)
    {
        var permissions = scope.TechnicalPermissionIds.ToArray();
        var grants = scope.GrantTechnicalPermissionIds;
        var revokes = scope.RemovedTechnicalPermissionIds ?? [];
        if (permissions.Length < 2 || grants is null || grants.Count == 0 || scope.AccountIds is null
            || scope.ReconcileRemovedTargets || scope.SynchronizationTargets is not null
            || scope.TechnicalRoleIds.Count > 0 || scope.RequestedTechnicalRoleIds.Count > 0
            || (scope.RemovedTechnicalRoleIds?.Count ?? 0) > 0 || (scope.RemovedRequestedTechnicalRoleIds?.Count ?? 0) > 0
            || grants.Intersect(revokes).Any() || !permissions.ToHashSet().SetEquals(grants.Concat(revokes)))
            return [];

        // Una relación histórica con un Rol también impide demostrar que un retiro es independiente.
        if (await db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(member => permissions.Contains(member.TechnicalPermissionId), ct))
            return [];
        var targets = await (from permission in db.TechnicalPermissions.AsNoTracking()
            join connector in db.Connectors.AsNoTracking() on permission.ConnectorId equals connector.Id
            join connection in db.TechnicalConnections.AsNoTracking() on connector.TechnicalConnectionId equals connection.Id
            join resource in db.TechnicalAccessResources.AsNoTracking() on permission.TechnicalAccessResourceId equals resource.Id
            where permissions.Contains(permission.Id) && connection.Type == TechnicalConnectionTypes.ActiveDirectoryLdap
                && permission.Action == "AdGroupMembership" && resource.ResourceType == TechnicalAccessResourceTypes.ActiveDirectoryGroup
                && resource.ExternalReferenceType == "SamAccountName" && resource.TechnicalConnectionId == connection.Id
                && resource.ParentTechnicalAccessResourceId == null
            select new Destination(permission.Id, permission.BusinessApplicationId, connector.Id,
                resource.Id, resource.ExternalReference, resource.ResolvedExternalReference)).ToArrayAsync(ct);
        if (targets.Length != permissions.Length || targets.Any(target => string.IsNullOrWhiteSpace(target.ExternalReference)))
            return [];
        foreach (var target in targets)
            if (targets.Any(other => (other.ApplicationId, other.ConnectorId) != (target.ApplicationId, target.ConnectorId)
                && (other.ResourceId == target.ResourceId || References(other).Intersect(References(target), StringComparer.OrdinalIgnoreCase).Any())))
                return [];
        return targets;
    }

    private static IEnumerable<string> References(Destination destination)
        => new[] { destination.ExternalReference, destination.ResolvedExternalReference }
            .Where(reference => !string.IsNullOrWhiteSpace(reference)).Select(reference => reference.Trim());

    private sealed record Destination(long PermissionId, long ApplicationId, long ConnectorId,
        long ResourceId, string ExternalReference, string ResolvedExternalReference);
}
