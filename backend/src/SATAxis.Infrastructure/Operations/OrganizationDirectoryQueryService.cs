using System.Data;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Infrastructure.Querying;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed class OrganizationDirectoryQueryService : IOrganizationDirectoryQueryService
{
    private readonly IApplicationDataSession _data;
    public OrganizationDirectoryQueryService(
        IApplicationDataSession data
    )
    {
        _data = data;
    }

    public async Task<IReadOnlyList<OrganizationUnitDirectoryItem>> GetUnitsAsync(
        int limit = 500,
        CancellationToken cancellationToken = default
    )
    {
        var units = _data.Query<OrganizationUnit>().Where(unit => !unit.IsDeleted);
        var unitTypes = _data.Query<OrganizationUnitType>().Where(unitType => !unitType.IsDeleted);
        var companies = _data.Query<Company>();
        var persons = _data.Query<Person>();
        var sysUsers = _data.QueryAll<SysUser>();

        return await (
                from unit in units
                join unitType in unitTypes on unit.OrganizationUnitTypeId equals unitType.Id
                orderby unit.Name, unit.Id
                select new OrganizationUnitDirectoryItem(
                    unit.PublicId,
                    unit.Code,
                    unit.Name,
                    unitType.PublicId,
                    unitType.Code,
                    unitType.Name,
                    unit.ParentOrganizationUnitId.HasValue
                        ? units.Where(parent => parent.Id == unit.ParentOrganizationUnitId.Value).Select(parent => (Guid?)parent.PublicId).FirstOrDefault()
                        : null,
                    unit.CompanyId.HasValue
                        ? companies.Where(company => company.Id == unit.CompanyId.Value).Select(company => (Guid?)company.PublicId).FirstOrDefault()
                        : null,
                    unit.ResponsiblePersonId.HasValue
                        ? persons.Where(person => person.Id == unit.ResponsiblePersonId.Value).Select(person => (Guid?)person.PublicId).FirstOrDefault()
                        : null,
                    unit.Status,
                    unit.Description,
                    unit.CreatedAt,
                    unit.CreatedBySysUserId.HasValue
                        ? sysUsers.Where(user => user.Id == unit.CreatedBySysUserId.Value).Select(user => (Guid?)user.PublicId).FirstOrDefault()
                        : null,
                    unit.UpdatedAt,
                    unit.UpdatedBySysUserId.HasValue
                        ? sysUsers.Where(user => user.Id == unit.UpdatedBySysUserId.Value).Select(user => (Guid?)user.PublicId).FirstOrDefault()
                        : null,
                    unit.DeletedAt,
                    unit.DeletedBySysUserId.HasValue
                        ? sysUsers.Where(user => user.Id == unit.DeletedBySysUserId.Value).Select(user => (Guid?)user.PublicId).FirstOrDefault()
                        : null,
                    unit.IsDeleted,
                    unit.RowVersion))
            .Take(Math.Clamp(limit, 1, 5000))
            .ToListAsync(cancellationToken);
    }

    public async Task<PagedResult<OrganizationUnitDirectoryItem>> SearchUnitsAsync(
        PagedRequest request,
        CancellationToken cancellationToken = default
    )
    {
        var units = _data.Query<OrganizationUnit>().Where(unit => !unit.IsDeleted);
        var unitTypes = _data.Query<OrganizationUnitType>().Where(unitType => !unitType.IsDeleted);
        var companies = _data.Query<Company>();
        var persons = _data.Query<Person>();
        var sysUsers = _data.QueryAll<SysUser>();

        var query = from unit in units
                    join unitType in unitTypes on unit.OrganizationUnitTypeId equals unitType.Id
                    select new { unit, unitType };

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            query = SqlServerTextSearch.WhereContains(query, request.Search, SqlServerTextSearch.UsesSqlServer(_data),
                x => x.unit.Name,
                x => x.unit.Code,
                x => x.unit.Description,
                x => x.unitType.Name);
        }

        var total = await query.CountAsync(cancellationToken);

        var isDesc = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        var orderedQuery = request.SortBy?.ToLowerInvariant() switch
        {
            "code" => isDesc ? query.OrderByDescending(x => x.unit.Code) : query.OrderBy(x => x.unit.Code),
            _ => isDesc ? query.OrderByDescending(x => x.unit.Name).ThenByDescending(x => x.unit.Id) : query.OrderBy(x => x.unit.Name).ThenBy(x => x.unit.Id)
        };

        var page = request.Page <= 0 ? 1 : request.Page;
        var pageSize = request.PageSize is <= 0 or > 1000 ? 50 : request.PageSize;

        var items = await (
                from item in orderedQuery.Skip((page - 1) * pageSize).Take(pageSize)
                select new OrganizationUnitDirectoryItem(
                    item.unit.PublicId,
                    item.unit.Code,
                    item.unit.Name,
                    item.unitType.PublicId,
                    item.unitType.Code,
                    item.unitType.Name,
                    item.unit.ParentOrganizationUnitId.HasValue
                        ? units.Where(parent => parent.Id == item.unit.ParentOrganizationUnitId.Value).Select(parent => (Guid?)parent.PublicId).FirstOrDefault()
                        : null,
                    item.unit.CompanyId.HasValue
                        ? companies.Where(company => company.Id == item.unit.CompanyId.Value).Select(company => (Guid?)company.PublicId).FirstOrDefault()
                        : null,
                    item.unit.ResponsiblePersonId.HasValue
                        ? persons.Where(person => person.Id == item.unit.ResponsiblePersonId.Value).Select(person => (Guid?)person.PublicId).FirstOrDefault()
                        : null,
                    item.unit.Status,
                    item.unit.Description,
                    item.unit.CreatedAt,
                    item.unit.CreatedBySysUserId.HasValue
                        ? sysUsers.Where(user => user.Id == item.unit.CreatedBySysUserId.Value).Select(user => (Guid?)user.PublicId).FirstOrDefault()
                        : null,
                    item.unit.UpdatedAt,
                    item.unit.UpdatedBySysUserId.HasValue
                        ? sysUsers.Where(user => user.Id == item.unit.UpdatedBySysUserId.Value).Select(user => (Guid?)user.PublicId).FirstOrDefault()
                        : null,
                    item.unit.DeletedAt,
                    item.unit.DeletedBySysUserId.HasValue
                        ? sysUsers.Where(user => user.Id == item.unit.DeletedBySysUserId.Value).Select(user => (Guid?)user.PublicId).FirstOrDefault()
                        : null,
                    item.unit.IsDeleted,
                    item.unit.RowVersion))
            .ToListAsync(cancellationToken);

        return new PagedResult<OrganizationUnitDirectoryItem>(items, total, page, pageSize);
    }

    public async Task<IReadOnlyList<OrganizationScopeSummary>> GetRootCompaniesAsync(
        CancellationToken cancellationToken = default
    )
    {
        return await _data.Query<Company>().OrderBy(x => x.Name)
            .Select(x => new OrganizationScopeSummary(x.PublicId, "company", x.Name, true)).ToListAsync(cancellationToken);
    }

    public async Task<OrganizationScopeSummary?> ResolveScopeAsync(
        string type,
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        if (type.Equals("company", StringComparison.OrdinalIgnoreCase))
        {
            return await _data.Query<Company>().Where(x => x.PublicId == id).Select(x => new OrganizationScopeSummary(x.PublicId, type, x.Name, false)).FirstOrDefaultAsync(cancellationToken);
        }
        if (type.Equals("orgUnit", StringComparison.OrdinalIgnoreCase)
            || type.Equals("unit", StringComparison.OrdinalIgnoreCase)
            || type.Equals("area", StringComparison.OrdinalIgnoreCase)
            || type.Equals("department", StringComparison.OrdinalIgnoreCase))
        {
            return await _data.Query<OrganizationUnit>().Where(x => x.PublicId == id).Select(x => new OrganizationScopeSummary(x.PublicId, type, x.Name, false)).FirstOrDefaultAsync(cancellationToken);
        }
        return null;
    }
}
