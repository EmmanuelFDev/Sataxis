using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Data;

public static class LaborRoleQueries
{
    public const string OperationalStatus = "Active";

    public static IQueryable<LaborRole> OperationallyEffective(
        this IQueryable<LaborRole> query
    )
    {
        return query.Where(role => !role.IsDeleted && role.Status == OperationalStatus);
    }
}
