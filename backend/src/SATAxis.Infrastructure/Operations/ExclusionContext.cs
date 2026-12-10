using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

internal readonly record struct ExclusionKey(long Person, long? Unit, long? Position, long? Role,
    long? Tribe, long? Squad, long? Chapter, long? Guild)
{
    internal static ExclusionKey Of(PersonAccessExclusion r) =>
        new(r.PersonId, r.OrganizationUnitId, r.PositionId, r.AgileRoleId, r.TribeId, r.SquadId, r.ChapterId, r.GuildId);
    internal static ExclusionKey Of(PersonAgileRoleAssignment a) =>
        new(a.PersonId, null, null, a.AgileRoleId, a.TribeId is > 0 ? a.TribeId : null, a.SquadId is > 0 ? a.SquadId : null,
            a.ChapterId is > 0 ? a.ChapterId : null, a.GuildId is > 0 ? a.GuildId : null);
    internal static ExclusionKey Of(long person, OrganizationUnitPosition pair) =>
        new(person, pair.OrganizationUnitId, pair.PositionId, null, null, null, null, null);
    internal string Origin => Position.HasValue ? "Position" : Tribe.HasValue ? "Tribe" :
        Squad.HasValue ? "Squad" : Chapter.HasValue ? "Chapter" : "Guild";
    internal PersonAccessExclusion New() => new()
    {
        PersonId = Person, OrganizationUnitId = Unit, PositionId = Position, AgileRoleId = Role,
        TribeId = Tribe, SquadId = Squad, ChapterId = Chapter, GuildId = Guild
    };
}

internal sealed record ExclusionContext(ExclusionKey Key, DateTimeOffset At, long? Assignment,
    long? Pair, PersonAgileRoleAssignment? Agile, bool Scheduled, bool Inactive, string Version)
{
    internal static async Task<ExclusionContext> FormalAsync(SataxisDbContext db, long person, long pairId,
        DateTimeOffset start, long? assignment, CancellationToken ct, string version = "")
    {
        var pair = await db.OrganizationUnitPositions.AsNoTracking().SingleAsync(x => x.Id == pairId, ct);
        var now = DateTimeOffset.UtcNow;
        return new(ExclusionKey.Of(person, pair), start > now ? start : now, assignment, pairId, null,
            start > now, false, version);
    }

    internal static async Task<ExclusionContext> AgileAsync(SataxisDbContext db, PersonAgileRoleAssignment row, CancellationToken ct)
    {
        var (_, period) = await AgileEnterpriseService.ReadAssignmentValidityAsync(db, row, ct);
        var now = DateTimeOffset.UtcNow;
        var at = period?.ValidFrom is { } start && start > now ? start : now;
        return new(ExclusionKey.Of(row), at, row.Id > 0 ? row.Id : null, null, row,
            at > now || row.StartDate > now, period?.Contains(at) != true, row.Id > 0 ? Convert.ToBase64String(row.RowVersion) : "");
    }

    internal static async Task<ExclusionContext> ResolveAsync(SataxisDbContext db, PersonAccessExclusionRequest input,
        long person, bool saving, CancellationToken ct)
    {
        var assignmentId = input.AssignmentId;
        if (input.RuleId.HasValue)
        {
            var existing = await db.PersonAccessExclusions.AsNoTracking()
                .SingleOrDefaultAsync(x => !x.IsDeleted && x.PersonId == person && x.PublicId == input.RuleId, ct)
                ?? throw new ArgumentException("No se encontró la exclusión de esta Identidad.");
            var key = ExclusionKey.Of(existing);
            if (key.Origin != input.Origin) throw new ArgumentException("El origen no coincide con la exclusión.");
            var now = DateTimeOffset.UtcNow;
            if (key.Position.HasValue)
            {
                assignmentId = await (from a in db.PersonOrganizationalAssignments.AsNoTracking()
                    join p in db.OrganizationUnitPositions on a.OrganizationUnitPositionId equals p.Id
                    where !a.IsDeleted && a.PersonId == person && p.PositionId == key.Position && p.OrganizationUnitId == key.Unit
                        && (existing.PendingPositionAssignmentId.HasValue ? a.Id == existing.PendingPositionAssignmentId :
                            a.ValidFrom <= now && (a.ValidTo == null || a.ValidTo > now))
                    select (Guid?)a.PublicId).FirstOrDefaultAsync(ct);
            }
            else
            {
                var matches = existing.PendingAgileAssignmentId.HasValue
                    ? db.PersonAgileRoleAssignments.Where(x => x.Id == existing.PendingAgileAssignmentId)
                    : AgileEffectiveAssignmentQuery.At(db, now);
                assignmentId = await matches.Where(x => x.PersonId == person && x.AgileRoleId == key.Role
                    && x.SquadId == key.Squad && x.TribeId == key.Tribe && x.ChapterId == key.Chapter && x.GuildId == key.Guild)
                    .Select(x => (Guid?)x.PublicId).FirstOrDefaultAsync(ct);
            }
            if (!assignmentId.HasValue) return new(key, now, null, null, null, false, true, "");
        }
        if (assignmentId.HasValue)
        {
            if (input.Origin == "Position")
            {
                var assignment = await db.PersonOrganizationalAssignments.AsNoTracking()
                    .SingleOrDefaultAsync(x => !x.IsDeleted && x.PersonId == person && x.PublicId == assignmentId, ct);
                if (assignment is null || assignment.ValidTo <= DateTimeOffset.UtcNow)
                    throw new ArgumentException("El puesto no está disponible para editar exclusiones.");
                return await FormalAsync(db, person, assignment.OrganizationUnitPositionId, assignment.ValidFrom,
                    assignment.Id, ct, Convert.ToBase64String(assignment.RowVersion));
            }
            var agile = await db.PersonAgileRoleAssignments.AsNoTracking()
                .SingleOrDefaultAsync(x => !x.IsDeleted && x.PersonId == person && x.PublicId == assignmentId && x.StructureType == input.Origin, ct);
            if (agile is null || agile.Status is not ("Active" or "Activo" or "Temporal") || agile.EndDate <= DateTimeOffset.UtcNow)
                throw new ArgumentException("La asignación Agile debe estar aplicada y disponible para editar exclusiones.");
            var resolved = await AgileAsync(db, agile, ct);
            if (saving && resolved.Inactive && !input.RuleId.HasValue)
                throw new ArgumentException("Esta asignación Agile no tiene vigencia efectiva. Consulte su historial.");
            return resolved;
        }
        if (saving) throw new ArgumentException("Guarde la selección junto con la asignación.");
        if (input.Origin == "Position")
        {
            var pair = await db.OrganizationUnitPositions.Where(x => x.PublicId == input.OrganizationUnitPositionId)
                .Select(x => x.Id).SingleOrDefaultAsync(ct);
            if (pair == 0) throw new ArgumentException("Seleccione una Unidad y una Posición.");
            return await FormalAsync(db, person, pair, input.ValidFrom ?? DateTimeOffset.UtcNow, null, ct);
        }
        var role = await db.AgileRoles.Where(x => x.PublicId == input.AgileRoleId).Select(x => x.Id).SingleOrDefaultAsync(ct);
        var row = new PersonAgileRoleAssignment { PersonId = person, AgileRoleId = role, StructureType = input.Origin,
            StartDate = input.ValidFrom, EndDate = input.ValidTo };
        switch (input.Origin)
        {
            case "Squad": row.SquadId = await db.AgileSquads.Where(x => x.PublicId == input.StructureId).Select(x => (long?)x.Id).SingleOrDefaultAsync(ct); break;
            case "Tribe": row.TribeId = await db.AgileTribes.Where(x => x.PublicId == input.StructureId).Select(x => (long?)x.Id).SingleOrDefaultAsync(ct); break;
            case "Chapter": row.ChapterId = await db.AgileChapters.Where(x => x.PublicId == input.StructureId).Select(x => (long?)x.Id).SingleOrDefaultAsync(ct); break;
            case "Guild": row.GuildId = await db.AgileGuilds.Where(x => x.PublicId == input.StructureId).Select(x => (long?)x.Id).SingleOrDefaultAsync(ct); break;
            default: throw new ArgumentException("El origen de la asignación no es válido.");
        }
        if (role == 0 || (row.SquadId ?? row.TribeId ?? row.ChapterId ?? row.GuildId) is null)
            throw new ArgumentException("Seleccione una estructura y un Rol Agile.");
        return await AgileAsync(db, row, ct);
    }
}
