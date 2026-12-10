using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class PersonIntegralAccountRoutes
{
    internal static Guid? ReadGroupId(ExecutionQueueItem origin)
    {
        if (origin.RequestSource != PersonDefinitionContinuation.Source || origin.JobType != ExecutionQueueTypes.AccessModelReconciliation)
            return null;
        using var payload = JsonDocument.Parse(origin.PayloadJson);
        return payload.RootElement.TryGetProperty("integralAccountGroupId", out var group)
            && group.ValueKind == JsonValueKind.String && group.TryGetGuid(out var id)
            && origin.CorrelationId == id.ToString("N") ? id : null;
    }

    internal static async Task<long[]> ReadSiblingIdsAsync(SataxisDbContext db, ExecutionQueueItem origin, CancellationToken ct)
    {
        if (ReadGroupId(origin) is not Guid group) return [];
        var siblings = await ReadGroupAsync(db, group, ct);
        return siblings.Where(row => row.Id != origin.Id && row.ParentExecutionQueueItemId == origin.ParentExecutionQueueItemId)
            .Select(row => row.Id).ToArray();
    }

    internal static async Task EnqueuePreparationsAsync(SataxisDbContext db, Guid group, long personId,
        IReadOnlyList<AcceptedLogicalAccountDecision> decisions, CancellationToken ct)
    {
        var origins = await ReadGroupAsync(db, group, ct);
        var routes = origins.Where(row => row.Status is not (ExecutionQueueStatuses.Cancelled or ExecutionQueueStatuses.Rejected))
            .Select(row => new { Origin = row, Scope = PolicyAccessReconciliationCheckpoint.Read(row.ResultJson)?.PersonScopes.GetValueOrDefault(personId) })
            .Where(row => row.Scope is { HasTechnicalTargets: true }).OrderBy(row => row.Origin.AvailableAt).ThenBy(row => row.Origin.Id).ToArray();
        foreach (var decision in decisions.Where(row => row.Mode is LogicalAccountDecisionMode.Automatic or LogicalAccountDecisionMode.Manual or LogicalAccountDecisionMode.Reuse))
        {
            var pair = await db.BusinessApplicationConnectors.AsNoTracking()
                .Where(row => row.BusinessApplication.PublicId == decision.ApplicationId && row.Connector.PublicId == decision.ConnectorId)
                .Select(row => new { row.BusinessApplicationId, row.ConnectorId }).SingleOrDefaultAsync(ct);
            if (pair is null) continue;
            var targets = await ReadPairTargetsAsync(db, pair.BusinessApplicationId, pair.ConnectorId, ct);
            var route = routes.FirstOrDefault(row => row.Scope!.TechnicalRoleIds.Intersect(targets.Roles).Any()
                || row.Scope.TechnicalPermissionIds.Intersect(targets.Permissions).Any());
            if (route is not null)
                await ScheduledLogicalAccountPreparation.EnqueueAsync(db, route.Origin, [decision], ct);
        }
    }

    internal static async Task<(long[] Roles, long[] Permissions)?> ReadSharedRecipientTargetsAsync(
        SataxisDbContext db, ExecutionQueueItem origin, long relationshipId, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(origin.PayloadJson);
        var decisions = payload.RootElement.GetProperty("logicalAccountDecisions").Deserialize<AcceptedLogicalAccountDecision[]>()!;
        var pair = await db.BusinessApplicationConnectors.AsNoTracking().Where(row => row.Id == relationshipId)
            .Select(row => new { row.BusinessApplicationId, row.ConnectorId, Application = row.BusinessApplication.PublicId,
                Connector = row.Connector.PublicId }).SingleOrDefaultAsync(ct);
        if (pair is null || !decisions.Any(row => row.ApplicationId == pair.Application && row.ConnectorId == pair.Connector))
            return null;
        return await ReadPairTargetsAsync(db, pair.BusinessApplicationId, pair.ConnectorId, ct);
    }

    private static async Task<(long[] Roles, long[] Permissions)> ReadPairTargetsAsync(SataxisDbContext db,
        long applicationId, long connectorId, CancellationToken ct)
    {
        var roles = await db.TechnicalRoles.AsNoTracking().Where(row => row.BusinessApplicationId == applicationId && row.ConnectorId == connectorId)
            .Select(row => row.Id).ToArrayAsync(ct);
        var permissions = await db.TechnicalPermissions.AsNoTracking().Where(row => row.BusinessApplicationId == applicationId && row.ConnectorId == connectorId)
            .Select(row => row.Id).ToArrayAsync(ct);
        return (roles, permissions);
    }

    private static async Task<ExecutionQueueItem[]> ReadGroupAsync(SataxisDbContext db, Guid group, CancellationToken ct)
    {
        var correlation = group.ToString("N");
        var rows = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
            .Where(row => !row.IsDeleted && row.CorrelationId == correlation && row.RequestSource == PersonDefinitionContinuation.Source
                && row.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && row.EntityType != nameof(Person)).ToArrayAsync(ct);
        return rows.Where(row => ReadGroupId(row) == group).ToArray();
    }
}
