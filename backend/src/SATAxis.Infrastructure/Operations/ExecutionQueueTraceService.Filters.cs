using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using System.Globalization;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ExecutionQueueTraceService
{
    private IQueryable<Person> MatchingPeople(string text) => SqlServerTextSearch.WhereContains(
        db.Persons.AsNoTracking().IgnoreQueryFilters(), text, db.Database.IsSqlServer(),
        person => person.FirstName,
        person => person.LastName,
        person => person.EmployeeNumber,
        person => person.FirstName + " " + person.LastName,
        person => person.LastName + " " + person.FirstName);

    private IQueryable<AccessRemediationTask> FilterTasks(IQueryable<AccessRemediationTask> query, string text, string state)
    {
        if (state.Length > 0) query = query.Where(x => (x.IsDeleted ? "Deleted" : x.Status) == state);
        if (text.Length == 0) return query;
        var people = MatchingPeople(text).Select(x => x.Id);
        var roles = SqlServerTextSearch.WhereContains(db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters(),
            text, db.Database.IsSqlServer(), role => role.Name).Select(x => x.Id);
        var permissions = SqlServerTextSearch.WhereContains(db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters(),
            text, db.Database.IsSqlServer(), permission => permission.Name).Select(x => x.Id);
        var textMatches = SqlServerTextSearch.WhereContains(query, text, db.Database.IsSqlServer(),
            task => task.TaskNumber, task => task.RemediationType).Select(task => task.Id);
        return query.Where(x => textMatches.Contains(x.Id)
            || x.PublicId.ToString().Contains(text)
            || x.PersonId.HasValue && people.Contains(x.PersonId.Value)
            || x.TechnicalRoleId.HasValue && roles.Contains(x.TechnicalRoleId.Value)
            || x.TechnicalPermissionId.HasValue && permissions.Contains(x.TechnicalPermissionId.Value));
    }

    private IQueryable<ExecutionQueueItem> FilterJobs(IQueryable<ExecutionQueueItem> query, string text, string state)
    {
        if (state.Length > 0) query = query.Where(x => x.Status == state);
        if (text.Length == 0) return query;
        var people = MatchingPeople(text).Select(x => x.Id);
        var tasks = FilterTasks(db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters(), text, "").Select(x => x.Id);
        var translatedTypes = ExecutionQueueJobTypeOrdering.LabelMap.Where(pair =>
                CultureInfo.GetCultureInfo("es-AR").CompareInfo.IndexOf(pair.Value, text,
                    CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)
            .Select(pair => pair.Key).ToArray();
        var textMatches = SqlServerTextSearch.WhereContains(query, text, db.Database.IsSqlServer(),
            item => item.JobType,
            item => item.OperationType,
            item => item.ErrorMessage,
            item => item.ProgressMessage,
            item => item.RequestSource).Select(item => item.Id);
        return query.Where(x => x.PublicId.ToString().Contains(text)
            || textMatches.Contains(x.Id)
            || translatedTypes.Contains(x.JobType)
            || x.EntityId.HasValue
                && (x.EntityType == nameof(Person) && people.Contains(x.EntityId.Value)
                    || x.EntityType == nameof(AccessRemediationTask) && tasks.Contains(x.EntityId.Value)));
    }
}
