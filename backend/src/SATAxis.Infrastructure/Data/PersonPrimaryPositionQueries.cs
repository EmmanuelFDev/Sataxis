using Microsoft.EntityFrameworkCore;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Data;

public static class PersonPrimaryPositionQueries
{
    public const string FilterName = "primaryPositionId";
    public const string SortName = "primaryPosition";

    public static IQueryable<Person> FilterByPosition(
        IQueryable<Person> people,
        SataxisDbContext db,
        string rawPositionId,
        DateTimeOffset instant
    )
    {
        if (!Guid.TryParse(rawPositionId, out var positionId) || positionId == Guid.Empty)
        {
            throw DynamicEntityQueryException.BadRequest(
                "PUBLIC_IDENTIFIER_INVALID",
                "El filtro 'primaryPositionId' debe recibir un identificador público válido.",
                $"filter.{FilterName}");
        }

        var assignments = CurrentPrimaryAssignments(db, instant);
        var matchingPersonIds =
            from assignment in assignments
            join pair in db.OrganizationUnitPositions.AsNoTracking()
                on assignment.OrganizationUnitPositionId equals pair.Id
            join position in db.Positions.AsNoTracking()
                on pair.PositionId equals position.Id
            where position.PublicId == positionId
            select assignment.PersonId;
        return people.Where(person => matchingPersonIds.Contains(person.Id));
    }

    public static IQueryable<Person> ApplyOrdering(
        IQueryable<Person> people,
        SataxisDbContext db,
        string? sortDir,
        DateTimeOffset instant
    )
    {
        var assignments = CurrentPrimaryAssignments(db, instant);
        var projection = people.Select(person => new
        {
            Person = person,
            PrimaryPositionName = (
                from assignment in assignments
                join pair in db.OrganizationUnitPositions.AsNoTracking()
                    on assignment.OrganizationUnitPositionId equals pair.Id
                join position in db.Positions.AsNoTracking()
                    on pair.PositionId equals position.Id
                where assignment.PersonId == person.Id
                orderby assignment.ValidFrom descending, assignment.Id descending
                select position.Name
            ).FirstOrDefault()
        });
        var descending = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
        var ordered = descending
            ? projection
                .OrderBy(item => item.PrimaryPositionName == null || item.PrimaryPositionName == string.Empty)
                .ThenByDescending(item => item.PrimaryPositionName)
                .ThenByDescending(item => item.Person.FirstName)
                .ThenByDescending(item => item.Person.LastName)
                .ThenByDescending(item => item.Person.EmployeeNumber)
                .ThenBy(item => item.Person.Id)
            : projection
                .OrderBy(item => item.PrimaryPositionName == null || item.PrimaryPositionName == string.Empty)
                .ThenBy(item => item.PrimaryPositionName)
                .ThenBy(item => item.Person.FirstName)
                .ThenBy(item => item.Person.LastName)
                .ThenBy(item => item.Person.EmployeeNumber)
                .ThenBy(item => item.Person.Id);
        return ordered.Select(item => item.Person);
    }

    internal static async Task<IReadOnlyDictionary<long, PersonPrimaryPositionSnapshot>> LoadByPersonAsync(
        SataxisDbContext db,
        IReadOnlyCollection<long> personIds,
        DateTimeOffset instant,
        CancellationToken cancellationToken
    )
    {
        if (personIds.Count == 0)
        {
            return new Dictionary<long, PersonPrimaryPositionSnapshot>();
        }

        var personIdArray = personIds.Distinct().ToArray();
        var assignments = CurrentPrimaryAssignments(db, instant)
            .Where(assignment => personIdArray.Contains(assignment.PersonId));
        var rows = await (
            from assignment in assignments
            join pair in db.OrganizationUnitPositions.AsNoTracking()
                on assignment.OrganizationUnitPositionId equals pair.Id
            join position in db.Positions.AsNoTracking()
                on pair.PositionId equals position.Id
            orderby assignment.ValidFrom descending, assignment.Id descending
            select new PersonPrimaryPositionSnapshot(
                assignment.PersonId,
                assignment.Id,
                position.PublicId,
                position.Name,
                assignment.ValidFrom)
        ).ToListAsync(cancellationToken);
        return rows
            .GroupBy(position => position.PersonId)
            .ToDictionary(group => group.Key, group => group.First());
    }

    internal static IQueryable<PersonOrganizationalAssignment> CurrentPrimaryAssignments(
        SataxisDbContext db,
        DateTimeOffset instant
    )
    {
        return db.PersonOrganizationalAssignments
            .AsNoTracking()
            .OperationallyEffectiveAt(db, instant)
            .Where(assignment => assignment.IsPrimary);
    }
}
