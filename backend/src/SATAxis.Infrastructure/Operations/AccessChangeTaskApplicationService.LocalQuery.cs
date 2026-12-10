using SATAxis.Application.Auth;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccessChangeTaskApplicationService
{
    private sealed record RequestSearch(long Id, string? Summary, string? PreviousName, string? Name);

    private IQueryable<ModelChangeRequest> FilteredRequests(string[] statuses, string? entityType, string? search, bool jobWindow)
        => FilteredRequests(_db, statuses, entityType, search, jobWindow);

    internal static IQueryable<ModelChangeRequest> FilteredRequests(SataxisDbContext _db, string[] statuses, string? entityType,
        string? search, bool jobWindow = false)
    {
        var query = _db.ModelChangeRequests.AsNoTracking()
            .Where(request => !UnavailableModelResources.EntityTypes.Contains(request.EntityType));
        // Los IDs de esta ventana son claves internas de la cola. Pueden coincidir con otra solicitud.
        if (jobWindow) return query.Where(x => false);
        if (statuses.Length > 0)
        {
            var allowed = statuses.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (allowed.Contains("Completed")) allowed.Add(ModelChangeRequestStatuses.Applied);
            if (allowed.Contains("Cancelled")) allowed.Add(ModelChangeRequestStatuses.Withdrawn);
            if (allowed.Contains("PendingExecution")) allowed.Add(ModelChangeRequestStatuses.Accepted);
            if (allowed.Contains("Paused")) allowed.UnionWith([ModelChangeRequestStatuses.PendingApproval, ModelChangeRequestStatuses.Accepted]);
            var values = allowed.ToArray();
            query = query.Where(x => values.Contains(x.Status));
        }
        if (!string.IsNullOrWhiteSpace(entityType))
        {
            var entity = entityType.Trim();
            query = query.Where(x => x.EntityType == entity);
        }
        if (string.IsNullOrWhiteSpace(search)) return query;
        var value = search.Trim();
        if (Guid.TryParse(value, out var id)) return query.Where(x => x.PublicId == id);
        var sql = _db.Database.IsSqlServer();
        var basic = SqlServerTextSearch.WhereContains(query, value, sql, x => x.EntityType, x => x.OperationType, x => x.CorrelationId);
        if (!sql) return basic;
        // No buscar sobre el comando privado. Una coincidencia expondría información por los totales.
        var fields = _db.Database.SqlQueryRaw<RequestSearch>("""
            SELECT r.Id, JSON_VALUE(r.PayloadJson,'$.action') AS Summary,
                COALESCE(JSON_VALUE(s.BeforeJson,'$.name'),JSON_VALUE(s.BeforeJson,'$.Name')) AS PreviousName,
                COALESCE(JSON_VALUE(s.AfterJson,'$.name'),JSON_VALUE(s.AfterJson,'$.Name')) AS Name
            FROM sataxis.ModelChangeRequest r
            INNER JOIN sataxis.ModelChangeSnapshot s ON s.ModelChangeRequestId = r.Id
            """);
        var matching = SqlServerTextSearch.WhereContains(fields, value, true, x => x.Summary, x => x.PreviousName, x => x.Name);
        return query.Where(r => basic.Any(b => b.Id == r.Id) || matching.Any(m => m.Id == r.Id));
    }

    private Task<List<AccessChangeTaskDto>> ReadLocalPageAsync(IQueryable<ModelChangeRequest> query, CancellationToken ct, bool actions = false)
        => ReadRequestRowsAsync(_db, query, ct, actions ? this : null);

    internal static async Task<List<AccessChangeTaskDto>> ReadRequestRowsAsync(SataxisDbContext _db,
        IQueryable<ModelChangeRequest> query, CancellationToken ct, AccessChangeTaskApplicationService? actions = null)
    {
        var rows = await query.Include(x => x.Snapshot).ToListAsync(ct);
        if (rows.Count == 0) return [];
        var actors = (await ReportUserPresentation.ReadAsync(_db, rows.Select(r => (long?)r.RequestedBySysUserId), ct: ct))
            .ToDictionary(x => x.InternalId);
        var ids = rows.Where(r => r.ExecutionQueueItemId.HasValue).Select(r => r.ExecutionQueueItemId!.Value).ToArray();
        Dictionary<long, Guid> jobs = ids.Length == 0 ? [] : await _db.ExecutionQueueItems.AsNoTracking()
            .Where(j => ids.Contains(j.Id)).ToDictionaryAsync(j => j.Id, j => j.PublicId, ct);
        var result = new List<AccessChangeTaskDto>(rows.Count);
        var current = actions is null ? null : await actions.ResolveCurrentApproverAsync(ct);
        foreach (var r in rows)
        {
            var dto = LocalDto(r, r.Snapshot,
                r.ExecutionQueueItemId is long key && jobs.TryGetValue(key, out var job) ? job : null,
                NotificationCatalogContext.ForRequest(r, r.Snapshot, actors.GetValueOrDefault(r.RequestedBySysUserId)));
            result.Add(current is null ? dto : await actions!.WithLocalActionsAsync(r, dto, current, ct));
        }
        return result;
    }
}
