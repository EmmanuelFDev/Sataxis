using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Data;

public static class PersonOrganizationalAssignmentQueries
{
    public const string CurrentOperationalSqlPredicate =
        "poa.IsDeleted=0 AND poa.ValidFrom<=SYSDATETIMEOFFSET() AND (poa.ValidTo IS NULL OR poa.ValidTo>SYSDATETIMEOFFSET())";

    public static IQueryable<PersonOrganizationalAssignment> OperationallyEffectiveAt(
        this IQueryable<PersonOrganizationalAssignment> query,
        SataxisDbContext db,
        DateTimeOffset instant
    )
    {
        return ApplyOperationalEffectiveness(
            query,
            db.Persons.IgnoreQueryFilters(),
            db.OrganizationUnitPositions.IgnoreQueryFilters(),
            db.OrganizationUnits.IgnoreQueryFilters(),
            db.Positions.IgnoreQueryFilters(),
            instant);
    }

    public static IQueryable<PersonOrganizationalAssignment> OperationallyEffectiveAt(
        this IQueryable<PersonOrganizationalAssignment> query,
        IApplicationDataSession db,
        DateTimeOffset instant
    )
    {
        return ApplyOperationalEffectiveness(
            query,
            db.QueryAll<Person>(),
            db.QueryAll<OrganizationUnitPosition>(),
            db.QueryAll<OrganizationUnit>(),
            db.QueryAll<Position>(),
            instant);
    }

    private static IQueryable<PersonOrganizationalAssignment> ApplyOperationalEffectiveness(
        IQueryable<PersonOrganizationalAssignment> query,
        IQueryable<Person> persons,
        IQueryable<OrganizationUnitPosition> unitPositions,
        IQueryable<OrganizationUnit> units,
        IQueryable<Position> positions,
        DateTimeOffset instant
    )
    {
        return
            from assignment in query
            join person in persons.Where(person => !person.IsDeleted && !person.CreationPending) on assignment.PersonId equals person.Id
            join pair in unitPositions.Where(pair => !pair.IsDeleted) on assignment.OrganizationUnitPositionId equals pair.Id
            join unit in units.Where(unit => !unit.IsDeleted) on pair.OrganizationUnitId equals unit.Id
            join position in positions.Where(position => !position.IsDeleted) on pair.PositionId equals position.Id
            where !assignment.IsDeleted
                  && assignment.ValidFrom <= instant
                  && (!assignment.ValidTo.HasValue || assignment.ValidTo > instant)
            select assignment;
    }

    public static string GetTemporalState(
        DateTimeOffset validFrom,
        DateTimeOffset? validTo,
        string? closureReason,
        DateTimeOffset instant
    )
    {
        if (validFrom > instant)
        {
            return "Programada";
        }

        if (!validTo.HasValue || validTo.Value > instant)
        {
            return "Vigente";
        }

        return string.IsNullOrWhiteSpace(closureReason) ? "Vencida" : "Finalizada";
    }
}
