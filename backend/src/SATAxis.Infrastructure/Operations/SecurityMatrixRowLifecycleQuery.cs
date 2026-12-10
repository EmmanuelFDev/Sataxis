using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class SecurityMatrixRowLifecycleQuery
{
    public static IQueryable<SecurityMatrixRow> Operational(
        SataxisDbContext db
    )
    {
        return from row in db.SecurityMatrixRows.AsNoTracking().IgnoreQueryFilters()
           join version in db.SecurityMatrixVersions.AsNoTracking().IgnoreQueryFilters()
               on row.SecurityMatrixVersionId equals version.Id
           join matrix in db.SecurityMatrices.AsNoTracking().IgnoreQueryFilters()
               on version.SecurityMatrixId equals matrix.Id
           where !row.IsDeleted
                 && !version.IsDeleted
                 && !matrix.IsDeleted
                 && version.Status != SecurityMatrixVersionStatuses.Rejected
                 && version.Status != SecurityMatrixVersionStatuses.Archived
           select row;
    }
}
