using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class OrganizationTreeAdministrationService
{
    public Task<PagedResult<OrganizationUnitOption>> GetOptionsAsync(string kind, int page, int pageSize,
        string? search, Guid? currentUnitId, Guid? selectedId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteReadOnlyAsync(_db, async ct => {
            using var budget = ReportReadBudget.Begin();
            var size = Math.Clamp(pageSize,1,200);
            IQueryable<OrganizationUnitOption> options;
            if (kind == "types")
                options = _db.OrganizationUnitTypes.AsNoTracking()
                    .Where(x => !x.IsDeleted && !x.CreationPending && (selectedId.HasValue ? x.PublicId == selectedId : x.Status == "Active"))
                    .Select(x => new OrganizationUnitOption { Id = x.PublicId,Code = x.Code,Name = x.Name,Status = x.Status });
            else if (kind == "parents")
            {
                var units = _db.OrganizationUnits.AsNoTracking().Where(x => !x.IsDeleted
                    && _db.OrganizationUnitTypes.Any(t => t.Id == x.OrganizationUnitTypeId && !t.IsDeleted));
                if (currentUnitId.HasValue)
                {
                    if (_db.Database.IsSqlServer())
                    {
                        var excluded = OrganizationUnitDescendantSql.MatchingIds(_db,currentUnitId.Value);
                        units = units.Where(x => !excluded.Contains(x.Id));
                    }
                    else
                    {
                        var excluded = await PersonOrganizationScopeQueries.ResolveUnitIdsAsync(_db,new Dictionary<string,string> {
                            [PersonOrganizationScopeQueries.TypeFilterName] = "organizationUnit",
                            [PersonOrganizationScopeQueries.IdFilterName] = currentUnitId.Value.ToString()
                        },ct) ?? [];
                        units = units.Where(x => !excluded.Contains(x.Id));
                    }
                }
                if (selectedId.HasValue) units = units.Where(x => x.PublicId == selectedId);
                options = units.Select(x => new OrganizationUnitOption { Id = x.PublicId,Code = x.Code,Name = x.Name,Status = x.Status });
            }
            else throw new System.ComponentModel.DataAnnotations.ValidationException("El selector organizativo solicitado no existe.");
            var term = search?.Trim();
            if (!string.IsNullOrEmpty(term)) options = options.Where(x => x.Name.Contains(term) || x.Code.Contains(term));
            var total = await options.CountAsync(ct);
            var current = Math.Clamp(page,1,Math.Max(1,(int)Math.Ceiling((double)total/size)));
            var items = await options.OrderBy(x => x.Name).ThenBy(x => x.Id).Skip((current-1)*size).Take(size).ToArrayAsync(ct);
            return new PagedResult<OrganizationUnitOption>(items,total,current,size);
        },cancellationToken);
}
