using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class OrganizationTreeAdministrationService
{
    public Task<OrganizationUnitTablePage> GetTableAsync(PagedRequest request, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteReadOnlyAsync(_db, async ct => {
            var size = Math.Clamp(request.PageSize, 1, 200);
            var filters = request.Filters?.ToDictionary(x => x.Key,x => x.Value, StringComparer.OrdinalIgnoreCase) ?? [];
            filters["search"] = request.Search ?? ""; filters["sortBy"] = request.SortBy ?? "name";
            filters["sortDir"] = request.SortDir ?? "asc"; filters["selectedColumns"] = "nombre";
            var keys = await new ReportService(_db).ReadFormalListKeyPageAsync("LIST_ORGANIZATION_UNITS", filters, request.Page, size, ct);
            using var budget = ReportReadBudget.Begin();
            var items = await GetItemsAsync(null, ct, keys.Ids);
            var byId = items.ToDictionary(x => x.Id);
            var publicIds = await _db.OrganizationUnits.AsNoTracking().Where(x => keys.Ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id,x => x.PublicId,ct);
            var peopleIds = items.Where(x => x.ResponsiblePersonId.HasValue).Select(x => x.ResponsiblePersonId!.Value).Distinct().ToArray();
            var people = await _db.Persons.AsNoTracking().Where(x => peopleIds.Contains(x.PublicId))
                .Select(x => new OrganizationUnitTablePerson(x.PublicId,x.EmployeeNumber,x.FirstName+" "+x.LastName,x.FirstName+" "+x.LastName+" · "+x.EmployeeNumber,x.Email)).ToArrayAsync(ct);
            var totalCount = await (from unit in _db.OrganizationUnits.AsNoTracking()
                join type in _db.OrganizationUnitTypes.AsNoTracking() on unit.OrganizationUnitTypeId equals type.Id
                where !unit.IsDeleted && !type.IsDeleted select unit.Id).CountAsync(ct);
            return new OrganizationUnitTablePage(keys.Ids.Select(id => byId[publicIds[id]]).ToArray(), keys.Total,keys.Page,size,totalCount,people);
        }, cancellationToken);
}
