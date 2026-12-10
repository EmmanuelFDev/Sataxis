using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Persistence;

/// <summary>Lee el seguimiento de acceso sin retener bloqueos operativos hasta el commit del modelo.</summary>
internal static class AccessRemediationDependencyQuery
{
    internal static IQueryable<AccessRemediationTask> ReadCommitted(SataxisDbContext db) =>
        db.Database.IsSqlServer() && !ReportReadScope.IsActive
            ? db.AccessRemediationTasks.FromSqlRaw(
                "SELECT * FROM [sataxis].[AccessRemediationTask] WITH (READCOMMITTED)")
            : db.AccessRemediationTasks;

    internal static IQueryable<SapRoleWriteAttempt> SapAttemptsReadCommitted(SataxisDbContext db) =>
        db.Database.IsSqlServer() && !ReportReadScope.IsActive
            ? db.Set<SapRoleWriteAttempt>().FromSqlRaw(
                "SELECT * FROM [sataxis].[SapRoleWriteAttempt] WITH (READCOMMITTED)")
            : db.Set<SapRoleWriteAttempt>();
}
