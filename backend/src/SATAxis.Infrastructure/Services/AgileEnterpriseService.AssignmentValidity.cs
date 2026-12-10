using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileEnterpriseService
{
    private static readonly string[] ActiveStructureStatuses = ["Activo", "Active"];
    private static readonly string[] AssignableStructureStatuses = ["Activo", "Active", "Inactivo", "Inactive"];

    public async Task<(AgileValidityPeriod? EffectiveValidity, bool StructureInactive)> GetAssignmentContextValidityAsync(string structureType, Guid structureId,
        Guid agileRoleId, CancellationToken ct = default)
    {
        var type = AgileStructureKinds.Normalize(structureType);
        var structure = await ResolveStructureInternalIdAsync(type, structureId, ct);
        var role = await ResolveAgileRoleInternalIdAsync(agileRoleId, ct);
        if (!structure.HasValue || !role.HasValue) return default;
        var context = await ReadAssignmentContextAsync(_db, type, structure.Value, role.Value, ct);
        return (context?.EffectiveValidity, context is { EffectiveValidity: null });
    }

    internal static async Task<(bool CanApply, AgileValidityPeriod? EffectiveValidity)> ReadAssignmentValidityAsync(SataxisDbContext db,
        PersonAgileRoleAssignment assignment, CancellationToken ct)
    {
        var structureId = assignment.TribeId ?? assignment.SquadId ?? assignment.ChapterId ?? assignment.GuildId;
        if (!structureId.HasValue) return default;
        var context = await ReadAssignmentContextAsync(db, assignment.StructureType, structureId.Value, assignment.AgileRoleId, ct);
        return (context is not null, context?.EffectiveValidity?.Intersect(new(assignment.StartDate, assignment.EndDate)));
    }

    private static async Task<AssignmentContext?> ReadAssignmentContextAsync(SataxisDbContext db, string type,
        long structureId, long roleId, CancellationToken ct)
    {
        var ids = RoleStructureIds(type, structureId);
        var configuration = await AssignmentConfigurations(db).SingleOrDefaultAsync(x =>
            x.AgileRoleId == roleId && x.StructureType == type && x.TribeId == ids.TribeId &&
            x.SquadId == ids.SquadId && x.ChapterId == ids.ChapterId && x.GuildId == ids.GuildId, ct);
        return ResolveAssignmentContext(type, configuration);
    }

    private static IQueryable<AgileStructureRoleConfiguration> AssignmentConfigurations(SataxisDbContext db) =>
        db.AgileStructureRoleConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && (x.Status == "Activo" || x.Status == "Active"))
            .Include(x => x.AgileRole).Include(x => x.Tribe).Include(x => x.Squad).ThenInclude(x => x!.Tribe)
            .Include(x => x.Chapter).Include(x => x.Guild);

    internal static async Task<Dictionary<long, DateTimeOffset?>> ReadAssignmentStartsAsync(SataxisDbContext db,
        long personId, long[] pendingIds, CancellationToken ct)
    {
        if (pendingIds.Length == 0) return [];
        var pending = db.PersonAgileRoleAssignments.AsNoTracking().Where(a =>
            !a.IsDeleted && a.PersonId == personId && pendingIds.Contains(a.Id));
        var assignments = await pending.ToListAsync(ct);
        var configs = await AssignmentConfigurations(db).Where(c => pending.Any(a =>
            a.StructureType == c.StructureType && a.AgileRoleId == c.AgileRoleId && a.TribeId == c.TribeId &&
            a.SquadId == c.SquadId && a.ChapterId == c.ChapterId && a.GuildId == c.GuildId))
            .ToDictionaryAsync(c => (c.StructureType, c.AgileRoleId, c.TribeId, c.SquadId, c.ChapterId, c.GuildId), ct);
        return assignments.ToDictionary(a => a.Id, a =>
        {
            configs.TryGetValue((a.StructureType, a.AgileRoleId, a.TribeId, a.SquadId, a.ChapterId, a.GuildId), out var configuration);
            var validity = ResolveAssignmentContext(a.StructureType, configuration)?.EffectiveValidity;
            return validity?.Intersect(new(a.StartDate, a.EndDate)).ValidFrom;
        });
    }

    private static AssignmentContext? ResolveAssignmentContext(string type, AgileStructureRoleConfiguration? configuration)
    {
        if (configuration?.AgileRole is not { IsDeleted: false } role || !ActiveStructureStatuses.Contains(role.Status))
            return null;

        var validity = new AgileValidityPeriod(configuration.ValidFrom, configuration.ValidTo)
            .Intersect(new(role.ValidFrom, role.ValidTo));
        return type switch
        {
            AgileStructureKinds.Tribe when configuration.Tribe is { IsDeleted: false } tribe && AssignableStructureStatuses.Contains(tribe.Status)
                => Context(tribe.Code, tribe.Name, ActiveStructureStatuses.Contains(tribe.Status),
                    validity.Intersect(new(tribe.StartDate, tribe.EndDate))),
            AgileStructureKinds.Squad when configuration.Squad is { IsDeleted: false, Tribe: { IsDeleted: false } parent } squad
                && AssignableStructureStatuses.Contains(squad.Status) && AssignableStructureStatuses.Contains(parent.Status)
                => Context(squad.Code, squad.Name, ActiveStructureStatuses.Contains(squad.Status) && ActiveStructureStatuses.Contains(parent.Status),
                    validity.Intersect(new(squad.StartDate, squad.EndDate)).Intersect(new(parent.StartDate, parent.EndDate))),
            AgileStructureKinds.Chapter when configuration.Chapter is { IsDeleted: false } chapter && AssignableStructureStatuses.Contains(chapter.Status)
                => Context(chapter.Code, chapter.Name, ActiveStructureStatuses.Contains(chapter.Status), validity),
            AgileStructureKinds.Guild when configuration.Guild is { IsDeleted: false } guild && AssignableStructureStatuses.Contains(guild.Status)
                => Context(guild.Code, guild.Name, ActiveStructureStatuses.Contains(guild.Status), validity),
            _ => null
        };

        AssignmentContext Context(string code, string name, bool isActive, AgileValidityPeriod period)
            => new(code, name, role.Code, role.Name, isActive ? period : null);
    }

    private sealed record AssignmentContext(string Code, string Name, string RoleCode, string RoleName, AgileValidityPeriod? EffectiveValidity);
}
