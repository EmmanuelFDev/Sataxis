using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public sealed class BusinessProcessCatalogService : IBusinessProcessCatalogService
{
    private readonly SataxisDbContext _db;

    public BusinessProcessCatalogService(SataxisDbContext db)
    {
        _db = db;
    }

    public async Task<PagedResult<BusinessProcess>> ListAsync(
        PagedRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var page = Math.Max(1, request.Page);
        var pageSize = request.PageSize is <= 0 or > 1000 ? 50 : request.PageSize;
        var query = _db.BusinessProcesses.AsNoTracking().Where(x => !x.IsDeleted);

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var term = request.Search.Trim();
            query = _db.Database.IsSqlServer()
                ? query.Where(x => EF.Functions.Collate(x.Code, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(term)
                    || EF.Functions.Collate(x.Name, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(term)
                    || EF.Functions.Collate(x.Description, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(term))
                : query.Where(x => x.Code.Contains(term) || x.Name.Contains(term) || x.Description.Contains(term));
        }

        if (request.Filters is { Count: > 0 })
        {
            if (request.Filters.TryGetValue("status", out var status)
                && !string.IsNullOrWhiteSpace(status))
            {
                query = query.Where(x => x.Status == status);
            }

            if (request.Filters.TryGetValue("companyScope", out var companyScope)
                && string.Equals(companyScope, "global", StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(x => x.CompanyId == null);
            }
            else if (request.Filters.TryGetValue("companyId", out var rawCompanyId)
                     && Guid.TryParse(rawCompanyId, out var companyPublicId)
                     && companyPublicId != Guid.Empty)
            {
                query = query.Where(x => x.Company != null && x.Company.PublicId == companyPublicId);
            }
        }

        var descending = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        query = request.SortBy?.Trim().ToLowerInvariant() switch
        {
            "code" => descending ? query.OrderBy(x => x.Code == "").ThenByDescending(x => x.Code).ThenBy(x => x.Id)
                : query.OrderBy(x => x.Code == "").ThenBy(x => x.Code).ThenBy(x => x.Id),
            "status" or "companyid" => Services.OrganizationCatalogDisplayOrdering.Apply(query, _db, request.SortBy!, request.SortDir, "BusinessProcess"),
            _ => Services.OrganizationCatalogDisplayOrdering.Apply(query, _db, "name", request.SortDir, "BusinessProcess"),
        };

        var total = await query.CountAsync(cancellationToken);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new PagedResult<BusinessProcess>(items, total, page, pageSize);
    }
}
