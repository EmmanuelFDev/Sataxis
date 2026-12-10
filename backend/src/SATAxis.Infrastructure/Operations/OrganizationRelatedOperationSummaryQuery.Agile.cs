using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class OrganizationRelatedOperationSummaryQuery
{
    private static async Task AddAgileAsync(SataxisDbContext db, string ownerType, long[] owners,
        List<RelatedOperationSubject> subjects, CancellationToken ct)
    {
        var kind = ownerType switch
        {
            nameof(AgileTribe) => "Tribe", nameof(AgileSquad) => "Squad",
            nameof(AgileChapter) => "Chapter", nameof(AgileGuild) => "Guild", _ => null
        };
        if (kind is null && ownerType is not (nameof(AgileRole) or nameof(AgileStructureRoleConfiguration))) return;
        var configurations = db.AgileStructureRoleConfigurations.IgnoreQueryFilters().AsNoTracking();
        if (kind is not null) configurations = configurations.Where(item => item.StructureType == kind && owners.Contains(item.StructureId));
        else if (ownerType == nameof(AgileRole)) configurations = configurations.Where(item => owners.Contains(item.AgileRoleId));
        else configurations = configurations.Where(item => owners.Contains(item.Id));

        if (ownerType != nameof(AgileStructureRoleConfiguration))
        {
            subjects.AddRange(await (from configuration in configurations
                join role in db.AgileRoles.IgnoreQueryFilters() on configuration.AgileRoleId equals role.Id
                select new RelatedOperationSubject(ownerType == nameof(AgileRole) ? configuration.AgileRoleId : configuration.StructureId,
                    nameof(AgileStructureRoleConfiguration), configuration.Id, configuration.PublicId,
                    "Configuración de Rol Agile", "Rol Agile " + role.Name + " · " + configuration.StructureType)).ToArrayAsync(ct));
        }
        var assignments = db.PersonAgileRoleAssignments.IgnoreQueryFilters().AsNoTracking();
        if (kind is not null)
        {
            assignments = kind switch
            {
                "Tribe" => assignments.Where(item => item.StructureType == kind && item.TribeId.HasValue && owners.Contains(item.TribeId.Value)),
                "Squad" => assignments.Where(item => item.StructureType == kind && item.SquadId.HasValue && owners.Contains(item.SquadId.Value)),
                "Chapter" => assignments.Where(item => item.StructureType == kind && item.ChapterId.HasValue && owners.Contains(item.ChapterId.Value)),
                _ => assignments.Where(item => item.StructureType == kind && item.GuildId.HasValue && owners.Contains(item.GuildId.Value))
            };
            subjects.AddRange(await (from assignment in assignments
                join person in db.Persons.IgnoreQueryFilters() on assignment.PersonId equals person.Id
                select new RelatedOperationSubject(kind == "Tribe" ? assignment.TribeId!.Value
                        : kind == "Squad" ? assignment.SquadId!.Value : kind == "Chapter" ? assignment.ChapterId!.Value : assignment.GuildId!.Value,
                    nameof(PersonAgileRoleAssignment), assignment.Id, assignment.PublicId, "Asignación Agile",
                    "Identidad " + person.FirstName + " " + person.LastName + " · " + assignment.AgileRoleName)).ToArrayAsync(ct));
        }
        else if (ownerType == nameof(AgileRole))
        {
            subjects.AddRange(await (from assignment in assignments
                join person in db.Persons.IgnoreQueryFilters() on assignment.PersonId equals person.Id
                where owners.Contains(assignment.AgileRoleId)
                select new RelatedOperationSubject(assignment.AgileRoleId, nameof(PersonAgileRoleAssignment),
                    assignment.Id, assignment.PublicId, "Asignación Agile", "Identidad " + person.FirstName + " " + person.LastName)).ToArrayAsync(ct));
        }
        else
        {
            subjects.AddRange(await (from assignment in assignments
                join configuration in configurations on assignment.AgileRoleId equals configuration.AgileRoleId
                join person in db.Persons.IgnoreQueryFilters() on assignment.PersonId equals person.Id
                where assignment.StructureType == configuration.StructureType
                    && (configuration.StructureType == "Tribe" && assignment.TribeId == configuration.StructureId
                        || configuration.StructureType == "Squad" && assignment.SquadId == configuration.StructureId
                        || configuration.StructureType == "Chapter" && assignment.ChapterId == configuration.StructureId
                        || configuration.StructureType == "Guild" && assignment.GuildId == configuration.StructureId)
                select new RelatedOperationSubject(configuration.Id, nameof(PersonAgileRoleAssignment),
                    assignment.Id, assignment.PublicId, "Asignación Agile", "Identidad " + person.FirstName + " " + person.LastName)).ToArrayAsync(ct));
        }
        if (ownerType == nameof(AgileTribe))
        {
            subjects.AddRange(await (from link in db.AgileTribeBusinessProcesses.IgnoreQueryFilters().AsNoTracking()
                join process in db.BusinessProcesses.IgnoreQueryFilters() on link.BusinessProcessId equals process.Id
                where owners.Contains(link.AgileTribeId)
                select new RelatedOperationSubject(link.AgileTribeId, nameof(AgileTribeBusinessProcess), link.Id,
                    null, "Proceso de negocio", "Proceso " + process.Name)).ToArrayAsync(ct));
        }
    }
}
