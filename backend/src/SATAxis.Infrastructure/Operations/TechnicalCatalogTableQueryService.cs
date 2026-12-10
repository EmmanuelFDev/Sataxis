using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed class TechnicalCatalogTableQueryService(SataxisDbContext db) : ITechnicalCatalogTableQueryService
{
    public Task<IReadOnlyList<GovernedEntityStateDto>> StatesAsync(bool connections, IReadOnlyList<Guid> ids, CancellationToken cancellationToken = default)
    {
        if (ids.Count > 500) throw new ArgumentException("La consulta de estados admite hasta quinientos identificadores.");
        return connections
            ? GovernedOperationSummaryQuery.CurrentStatesByEntityAsync<TechnicalConnection>(db, nameof(TechnicalConnection), ids, cancellationToken)
            : GovernedOperationSummaryQuery.CurrentStatesByEntityAsync<Connector>(db, nameof(Connector), ids, cancellationToken);
    }

    public Task<TechnicalCatalogListPage> ListAsync(bool connections, PagedRequest request, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteReadOnlyAsync(db, async ct =>
        {
            var size = Math.Clamp(request.PageSize, 1, 200);
            var code = connections ? "LIST_TECHNICAL_CONNECTIONS" : "LIST_CONNECTORS";
            var type = connections ? nameof(TechnicalConnection) : nameof(Connector);
            var filters = request.Filters?.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase)
                ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(request.Search)) filters["search"] = request.Search;
            filters["sortBy"] = request.SortBy ?? "name"; filters["sortDir"] = request.SortDir ?? "asc";
            filters["selectedColumns"] = "nombre";
            var keyPage = await new ReportService(db).ReadTechnicalListKeyPageAsync(code, filters, request.Page, size, ct);
            var ids = keyPage.Ids;
            var query = connections
                ? from connection in db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                  join platform in db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters() on connection.TechnicalPlatformId equals platform.Id
                  where ids.Contains(connection.Id)
                  select new Row { Id = connection.Id, PublicId = connection.PublicId, RowVersion = connection.RowVersion,
                      Name = connection.Name, Code = connection.Code, Type = connection.Type, Description = connection.Description, Status = connection.Status,
                      PlatformId = platform.PublicId, PlatformCode = platform.Code, PlatformName = platform.Name,
                      CreationPending = connection.CreationPending, CreatedAt = connection.CreatedAt, UpdatedAt = connection.UpdatedAt,
                      ConnectorCount = db.Connectors.IgnoreQueryFilters().Count(connector => connector.TechnicalConnectionId == connection.Id && !connector.IsDeleted) }
                : from connector in db.Connectors.AsNoTracking().IgnoreQueryFilters()
                  join connection in db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters() on connector.TechnicalConnectionId equals connection.Id
                  join platform in db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters() on connection.TechnicalPlatformId equals platform.Id
                  where ids.Contains(connector.Id)
                  select new Row { Id = connector.Id, PublicId = connector.PublicId, RowVersion = connector.RowVersion,
                      Name = connector.Name, Code = connector.Code, Type = connection.Type, Description = connector.Description, Status = connector.Status,
                      PlatformId = platform.PublicId, PlatformCode = platform.Code, PlatformName = platform.Name,
                      ConnectionId = connection.PublicId, ConnectionCode = connection.Code, ConnectionName = connection.Name,
                      CreationPending = connector.CreationPending, CreatedAt = connector.CreatedAt, UpdatedAt = connector.UpdatedAt };
            using var budget = ReportReadBudget.Begin();
            var rows = await query.ToDictionaryAsync(row => row.Id, ct);
            var owners = rows.Values.ToDictionary(row => row.Id, row => row.PublicId);
            var own = await GovernedOperationSummaryQuery.LatestByEntityAsync(db, type, owners, ct);
            var pending = await EntityPendingOperationSummaryQuery.VisibleAsync(db, type, owners, own, ct);
            var directory = connections ? await ExternalDirectoryConfiguration.ReadStateAsync(db, ct) : null;
            var totalCount = connections ? await db.TechnicalConnections.IgnoreQueryFilters().CountAsync(row => !row.IsDeleted, ct)
                : await db.Connectors.IgnoreQueryFilters().CountAsync(row => !row.IsDeleted, ct);
            var items = ids.Select(id =>
            {
                var row = rows[id];
                var operations = own.GetValueOrDefault(id) ?? [];
                var deletion = operations.FirstOrDefault(operation => operation.OperationType == ExecutionOperationTypes.Delete && operation.BlocksEntityOperations);
                return new TechnicalCatalogListItem(row.PublicId, Convert.ToBase64String(row.RowVersion), row.Code, row.Name, row.Type,
                    row.Description, row.Status, row.PlatformId, row.PlatformCode, row.PlatformName,
                    row.ConnectionId, row.ConnectionCode, row.ConnectionName, row.ConnectorCount, keyPage.Environments.GetValueOrDefault(id) ?? "Production",
                    row.CreationPending, row.CreatedAt, row.UpdatedAt,
                    directory is not null && directory.ConnectionId == row.PublicId,
                    directory is not null && directory.ConnectionId == row.PublicId && directory.Enabled,
                    deletion is not null, deletion?.TaskId, operations, pending.GetValueOrDefault(id) ?? []);
            }).ToArray();
            return new TechnicalCatalogListPage(items, keyPage.Total, keyPage.Page, size, totalCount);
        }, cancellationToken, IsolationLevel.Snapshot);

    private sealed class Row
    {
        public long Id { get; init; }
        public Guid PublicId { get; init; }
        public byte[] RowVersion { get; init; } = [];
        public string Code { get; init; } = "";
        public string Name { get; init; } = "";
        public string Type { get; init; } = "";
        public string Description { get; init; } = "";
        public string Status { get; init; } = "";
        public Guid? PlatformId { get; init; }
        public string PlatformCode { get; init; } = "";
        public string PlatformName { get; init; } = "";
        public Guid? ConnectionId { get; init; }
        public string ConnectionCode { get; init; } = "";
        public string ConnectionName { get; init; } = "";
        public int? ConnectorCount { get; init; }
        public bool CreationPending { get; init; }
        public DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset? UpdatedAt { get; init; }
    }
}
