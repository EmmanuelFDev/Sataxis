using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

/// <summary>Evalúa la transición sobre copias de lectura, sin ampliar a fuentes que siguen inefectivas.</summary>
internal sealed class AgileReconciliationSourceSelectionService(SataxisDbContext db)
{
    public async Task<IReadOnlySet<long>> GetEligibleAssignmentsAsync(IReadOnlyCollection<long> assignmentIds,
        string entityType, long entityId, JsonElement snapshot, bool effective, DateTimeOffset effectiveDate,
        CancellationToken cancellationToken)
    {
        if (assignmentIds.Count == 0) return new HashSet<long>();
        var assignments = await db.PersonAgileRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => assignmentIds.Contains(x.Id) && !x.IsDeleted).ToArrayAsync(cancellationToken);
        var roles = await db.AgileRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted || entityType == nameof(AgileRole) && x.Id == entityId)
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var configurations = await db.AgileStructureRoleConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted || entityType == nameof(AgileStructureRoleConfiguration) && x.Id == entityId)
            .ToArrayAsync(cancellationToken);
        var tribes = await db.AgileTribes.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted || entityType == nameof(AgileTribe) && x.Id == entityId)
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var squads = await db.AgileSquads.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted || entityType == nameof(AgileSquad) && x.Id == entityId)
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var chapters = await db.AgileChapters.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted || entityType == nameof(AgileChapter) && x.Id == entityId)
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var guilds = await db.AgileGuilds.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted || entityType == nameof(AgileGuild) && x.Id == entityId)
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        // Sólo se modifica la copia del agregado cambiado: el resto conserva su vigencia real.
        var status = effective ? "Active" : "Inactive";
        switch (entityType)
        {
            case nameof(AgileRole) when roles.TryGetValue(entityId, out var role):
                role.Status = status; role.ValidFrom = null; role.ValidTo = null; break;
            case nameof(AgileStructureRoleConfiguration):
                var configuration = configurations.Single(x => x.Id == entityId);
                configuration.Status = status; configuration.ValidFrom = null; configuration.ValidTo = null; break;
            case nameof(AgileTribe) when tribes.TryGetValue(entityId, out var tribe):
                tribe.Status = status; tribe.StartDate = null; tribe.EndDate = null; break;
            case nameof(AgileSquad) when squads.TryGetValue(entityId, out var squad):
                squad.Status = status; squad.StartDate = null; squad.EndDate = null;
                foreach (var property in snapshot.EnumerateObject())
                {
                    if (!property.Name.Equals("TribeId", StringComparison.OrdinalIgnoreCase)) continue;
                    if (property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var parentId))
                        squad.TribeId = parentId;
                    else if (property.Value.ValueKind == JsonValueKind.String && property.Value.TryGetGuid(out var publicId))
                        squad.TribeId = tribes.Values.Single(x => x.PublicId == publicId).Id;
                    else throw new InvalidOperationException("La Tribu del cambio de Squad no puede resolverse.");
                }
                break;
            case nameof(AgileChapter) when chapters.TryGetValue(entityId, out var chapter): chapter.Status = status; break;
            case nameof(AgileGuild) when guilds.TryGetValue(entityId, out var guild): guild.Status = status; break;
            default: throw new InvalidOperationException("El agregado del cambio Agile no puede resolverse.");
        }
        var eligible = new HashSet<long>();
        foreach (var assignment in assignments)
        {
            if (!EffectiveAccessCalculationService.IsActive(assignment.Status)
                || !EffectiveAccessCalculationService.IsWithin(assignment.StartDate, assignment.EndDate, effectiveDate)
                || !roles.TryGetValue(assignment.AgileRoleId, out var role)
                || !EffectiveAccessCalculationService.IsActive(role.Status)
                || !EffectiveAccessCalculationService.IsWithin(role.ValidFrom, role.ValidTo, effectiveDate)) continue;
            var structure = EffectiveAccessCalculationService.ResolveActiveStructure(assignment, effectiveDate, tribes, squads, chapters, guilds);
            if (structure is null) continue;
            if (configurations.Any(x => x.AgileRoleId == assignment.AgileRoleId
                && x.StructureType.Equals(structure.Value.Type, StringComparison.OrdinalIgnoreCase)
                && x.StructureId == structure.Value.Id && EffectiveAccessCalculationService.IsActive(x.Status)
                && EffectiveAccessCalculationService.IsWithin(x.ValidFrom, x.ValidTo, effectiveDate))) eligible.Add(assignment.Id);
        }
        return eligible;
    }
}
