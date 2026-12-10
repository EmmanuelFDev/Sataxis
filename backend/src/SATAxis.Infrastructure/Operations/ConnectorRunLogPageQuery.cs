using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Querying;

namespace SATAxis.Infrastructure.Operations;

internal static class ConnectorRunLogPageQuery
{
    internal static async Task<PagedResult<ConnectorRunLog>> ReadAsync(IQueryable<ConnectorRunLog> source,
        long? runId, ConnectorRunLogQuery request, CancellationToken ct)
    {
        var pageSize = Math.Clamp(request.PageSize, 1, 200);
        var page = Math.Clamp(request.Page, 1, 1_000_000);
        if (!runId.HasValue) return new([], 0, 1, pageSize);
        var level = request.Level?.Trim() ?? string.Empty;
        var search = request.Search?.Trim() ?? string.Empty;
        var query = Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AsNoTracking(source)
            .Where(log => log.ConnectorRunId == runId.Value);
        if (level.Length > 0) query = query.Where(log => log.Level == level);
        if (search.Length > 0) query = query.Where(log => log.Message.Contains(search));
        var total = await query.CountAsync(ct);
        page = Math.Min(page, Math.Max(1, (int)Math.Ceiling(total / (double)pageSize)));
        var descending = request.SortDir == "desc";
        var keys = Order(query, descending).Skip((page - 1) * pageSize).Take(pageSize).Select(log => log.Id);
        // La subconsulta sigue en SQL. El payload se recupera únicamente para
        // las claves paginadas, incluso al pedir una página avanzada.
        var items = await Order(query.Where(log => keys.Contains(log.Id)), descending).ToListAsync(ct);
        return new(items, total, page, pageSize);
    }

    private static IOrderedQueryable<ConnectorRunLog> Order(IQueryable<ConnectorRunLog> query, bool descending)
        => descending ? query.OrderByDescending(log => log.Timestamp).ThenByDescending(log => log.Id)
            : query.OrderBy(log => log.Timestamp).ThenBy(log => log.Id);
}
