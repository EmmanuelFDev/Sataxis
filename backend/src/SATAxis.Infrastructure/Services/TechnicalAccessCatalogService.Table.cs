using System.Globalization;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Operations;
using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class TechnicalAccessCatalogService
{
    public Task<TechnicalAccessTablePage> SearchTableAsync(bool roles, string? search,
        Guid? businessApplicationId, Guid? connectorId, int page, int pageSize,
        CancellationToken cancellationToken = default, bool includeInactive = true,
        string? sortBy = null, string? sortDir = null, string? status = null)
        => _db.Database.IsSqlServer() && string.Equals(sortBy, "governance", StringComparison.OrdinalIgnoreCase)
            ? SataxisEfTransaction.ExecuteReadOnlyAsync(_db, token => SearchTableCoreAsync(roles, search, businessApplicationId,
                connectorId, page, pageSize, token, includeInactive, sortBy, sortDir, status, null), cancellationToken, IsolationLevel.Snapshot)
            : SearchTableCoreAsync(roles, search, businessApplicationId, connectorId, page, pageSize, cancellationToken,
                includeInactive, sortBy, sortDir, status, null);

    internal Task<TechnicalAccessTablePage> SearchReportWindowAsync(bool roles, long[] rootIds, string? search,
        Guid? businessApplicationId, Guid? connectorId, CancellationToken ct, string? sortBy, string? sortDir, string? status)
    {
        if (rootIds.Length > 100) throw new ArgumentException("La ventana del catálogo del reporte admite hasta cien registros.");
        return SearchTableCoreAsync(roles, search, businessApplicationId, connectorId, 1, 100, ct, true, sortBy, sortDir, status, rootIds);
    }

    private async Task<TechnicalAccessTablePage> SearchTableCoreAsync(bool roles, string? search,
        Guid? businessApplicationId, Guid? connectorId, int page, int pageSize, CancellationToken cancellationToken,
        bool includeInactive, string? sortBy, string? sortDir, string? status, long[]? reportRootIds)
    {
        (page, pageSize) = NormalizePaging(page, pageSize);
        var trackingOrder = string.Equals(sortBy, "governance", StringComparison.OrdinalIgnoreCase);
        (long[] Ids, int Total, int Page)? keyPage = null;
        if (trackingOrder && _db.Database.IsSqlServer() && reportRootIds is null)
        {
            keyPage = await new ReportService(_db).ReadTechnicalCatalogKeyPageAsync(roles, search, businessApplicationId,
                connectorId, !includeInactive ? "Active" : status, page, pageSize, sortDir, cancellationToken);
            if (keyPage.Value.Ids.Length == 0) return new([], 0, 1, pageSize);
            reportRootIds = keyPage.Value.Ids;
            page = keyPage.Value.Page;
            trackingOrder = false;
        }
        var data = roles
            ? await SearchRolesInternalAsync(search, businessApplicationId, connectorId, keyPage.HasValue ? 1 : page, pageSize,
                cancellationToken, includeInactive, sortBy, sortDir, trackingOrder, status, reportRootIds: reportRootIds)
            : await SearchPermissionsInternalAsync(search, businessApplicationId, connectorId, keyPage.HasValue ? 1 : page, pageSize,
                cancellationToken, includeInactive, sortBy, sortDir, trackingOrder, status, reportRootIds: reportRootIds);
        var lastPage = Math.Max(1, (int)Math.Ceiling((double)data.Total / pageSize));
        if (!keyPage.HasValue && page > lastPage)
            return await SearchTableCoreAsync(roles, search, businessApplicationId, connectorId, lastPage, pageSize,
                cancellationToken, includeInactive, sortBy, sortDir, status, reportRootIds);
        var summaries = await GovernedOperationSummaryQuery.LatestByEntityAsync(_db,
            roles ? "TechnicalRole" : "TechnicalPermission",
            data.Items.ToDictionary(x => x.InternalId, x => x.Id), cancellationToken);
        var pending = await EntityPendingOperationSummaryQuery.VisibleAsync(_db, roles ? nameof(SATAxis.Domain.Entities.TechnicalRole) : nameof(SATAxis.Domain.Entities.TechnicalPermission),
            data.Items.ToDictionary(item => item.InternalId, item => item.Id), summaries, cancellationToken, ownAlreadyProjected: true);
        IEnumerable<TechnicalAccessTableItem> items = data.Items.Select(item =>
        {
            var operations = summaries.GetValueOrDefault(item.InternalId) ?? [];
            return new TechnicalAccessTableItem(item, operations,
                operations.FirstOrDefault(GovernedOperationPresentation.BlocksTechnicalModel)?.TaskId)
            { PendingOperations = pending.GetValueOrDefault(item.InternalId) ?? [] };
        });
        if (trackingOrder)
        {
            var comparer = StringComparer.Create(CultureInfo.GetCultureInfo("es"), true);
            var labels = items.Select(item => new { Item = item,
                Label = GovernedOperationPresentation.Label(item.PendingOperations.FirstOrDefault()) });
            var ordered = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase)
                ? labels.OrderBy(x => x.Label.Length == 0).ThenByDescending(x => x.Label, comparer)
                    .ThenBy(x => x.Item.Access.Name, comparer).ThenBy(x => x.Item.Access.InternalId)
                : labels.OrderBy(x => x.Label.Length == 0).ThenBy(x => x.Label, comparer)
                    .ThenBy(x => x.Item.Access.Name, comparer).ThenBy(x => x.Item.Access.InternalId);
            items = ordered.Skip((page - 1) * pageSize).Take(pageSize).Select(x => x.Item);
        }
        if (keyPage.HasValue)
        {
            var byId = items.ToDictionary(item => item.Access.InternalId);
            return new(keyPage.Value.Ids.Where(byId.ContainsKey).Select(id => byId[id]).ToArray(), keyPage.Value.Total, keyPage.Value.Page, pageSize);
        }
        return new(items.ToArray(), data.Total, page, pageSize);
    }
}
