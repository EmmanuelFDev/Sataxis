using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static partial class OrganizationRelatedOperationSummaryQuery
{
    private static readonly JsonSerializerOptions ProposalJson = new(JsonSerializerDefaults.Web);
    private sealed record Proposal(long TaskId, long EntityId, string EntityType, string OperationType, string Before, string After, string Payload);
    private sealed record ProposalPayload(string? OperationVariant, string? ModelDefinitionJson);
    private sealed record ProposalLink(long OwnerId, Proposal Proposal, string TypeLabel);

    private static T? Read<T>(string json) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(json, ProposalJson); }
        catch (JsonException) { return null; }
    }

    private static IEnumerable<T> Changed<T>(IEnumerable<T>? before, IEnumerable<T>? after)
        => (before ?? []).Except(after ?? []).Concat((after ?? []).Except(before ?? [])).Distinct();

    private static async Task AddProposalsAsync(SataxisDbContext db, string ownerType,
        IReadOnlyDictionary<long, Guid> owners, List<RelatedOperationSubject> subjects, CancellationToken ct)
    {
        // El catálogo de Roles sólo muestra tareas propias y de composición, no sus asignaciones.
        if (ownerType is nameof(LaborRole) or nameof(OrganizationUnit)) return;
        // Sólo fotografías raíz de productores conocidos. Una relación propuesta no existe aún en las tablas.
        // Conservar también raíces aplicadas: pueden tener hijos que todavía requieren resolución.
        string[] families = ownerType switch
        {
            nameof(OrganizationUnit) => [nameof(OrganizationUnit), nameof(Person), nameof(PersonOrganizationalAssignment)],
            nameof(Position) => [nameof(OrganizationUnit)],
            nameof(LaborRole) => [nameof(OrganizationUnit), nameof(Position), nameof(Person), nameof(PersonAdditionalLaborRoleAssignment)],
            nameof(OrganizationUnitType) => [nameof(OrganizationUnit)],
            nameof(CostCenter) => [nameof(Person)],
            nameof(BusinessProcess) => [nameof(BusinessApplication), nameof(AgileTribe)],
            nameof(AgileRole) => [nameof(AgileStructureRoleConfiguration)],
            nameof(AgileTribe) => [nameof(AgileSquad), nameof(AgileStructureRoleConfiguration), nameof(Person), nameof(PersonAgileRoleAssignment)],
            nameof(AgileStructureRoleConfiguration) => [nameof(Person), nameof(PersonAgileRoleAssignment)],
            _ => [nameof(AgileStructureRoleConfiguration), nameof(Person), nameof(PersonAgileRoleAssignment)]
        };
        var queue = await ScopedProposalQueueAsync(db, ownerType, owners, subjects, families, ct);
        var jobs = GovernedExecutionQueueJobTypes.All.ToArray();
        var proposals = await (from task in queue.IgnoreQueryFilters().AsNoTracking()
            join snapshot in db.AccessChangeEntitySnapshots.IgnoreQueryFilters().AsNoTracking() on task.Id equals snapshot.ExecutionQueueItemId
            where !task.IsDeleted && !snapshot.IsDeleted && task.EntityId == snapshot.EntityId
                && task.EntityType == snapshot.EntityType && EF.Constant(jobs).Contains(task.JobType)
                // La cola ya exige estas familias. Expresarlo también sobre la
                // instantánea evita partir de todas las familias antes del join.
                && EF.Constant(families).Contains(snapshot.EntityType)
            select new Proposal(task.Id, snapshot.EntityId, snapshot.EntityType, task.OperationType, snapshot.BeforeJson, snapshot.AfterJson, task.PayloadJson)).ToArrayAsync(ct);
        var links = new List<ProposalLink>();
        await AddFormalProposalsAsync(db, ownerType, owners, proposals, links, ct);
        await AddAgileProposalsAsync(db, ownerType, owners, proposals, links, ct);
        foreach (var family in links.DistinctBy(link => (link.OwnerId, link.Proposal.TaskId)).GroupBy(link => link.Proposal.EntityType))
        {
            var ids = family.Select(link => link.Proposal.EntityId).Distinct().ToArray();
            var roots = await RootLabelsAsync(db, family.Key, ids, ct);
            foreach (var link in family)
                if (roots.TryGetValue(link.Proposal.EntityId, out var root))
                    subjects.Add(new(link.OwnerId, family.Key, link.Proposal.EntityId, root.PublicId, link.TypeLabel, root.Label)
                        { OnlyTaskId = link.Proposal.TaskId });
        }
    }

    private sealed record RootLabel(long Id, Guid PublicId, string Label);
    private static async Task<Dictionary<long, RootLabel>> RootLabelsAsync(SataxisDbContext db, string type, long[] ids, CancellationToken ct)
    {
        IQueryable<RootLabel> query = type switch
        {
            nameof(OrganizationUnit) => db.OrganizationUnits.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).Select(x => new RootLabel(x.Id, x.PublicId, "Unidad " + x.Name)),
            nameof(Position) => db.Positions.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).Select(x => new RootLabel(x.Id, x.PublicId, "Posición " + x.Name)),
            nameof(Person) => db.Persons.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).Select(x => new RootLabel(x.Id, x.PublicId, "Identidad " + x.FirstName + " " + x.LastName)),
            nameof(BusinessApplication) => db.BusinessApplications.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).Select(x => new RootLabel(x.Id, x.PublicId, "Aplicación " + x.Name)),
            nameof(AgileTribe) => db.AgileTribes.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).Select(x => new RootLabel(x.Id, x.PublicId, "Tribe " + x.Name)),
            nameof(AgileSquad) => db.AgileSquads.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).Select(x => new RootLabel(x.Id, x.PublicId, "Squad " + x.Name)),
            nameof(AgileStructureRoleConfiguration) => from x in db.AgileStructureRoleConfigurations.IgnoreQueryFilters()
                join role in db.AgileRoles.IgnoreQueryFilters() on x.AgileRoleId equals role.Id
                where ids.Contains(x.Id) select new RootLabel(x.Id, x.PublicId, "Rol Agile " + role.Name + " · " + x.StructureType),
            nameof(PersonOrganizationalAssignment) => from x in db.PersonOrganizationalAssignments.IgnoreQueryFilters()
                join person in db.Persons.IgnoreQueryFilters() on x.PersonId equals person.Id
                where ids.Contains(x.Id) select new RootLabel(x.Id, x.PublicId, "Identidad " + person.FirstName + " " + person.LastName),
            nameof(PersonAdditionalLaborRoleAssignment) => from x in db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters()
                join person in db.Persons.IgnoreQueryFilters() on x.PersonId equals person.Id
                where ids.Contains(x.Id) select new RootLabel(x.Id, x.PublicId, "Identidad " + person.FirstName + " " + person.LastName),
            nameof(PersonAgileRoleAssignment) => from x in db.PersonAgileRoleAssignments.IgnoreQueryFilters()
                join person in db.Persons.IgnoreQueryFilters() on x.PersonId equals person.Id
                where ids.Contains(x.Id) select new RootLabel(x.Id, x.PublicId, "Identidad " + person.FirstName + " " + person.LastName),
            _ => throw new InvalidOperationException("Productor de propuesta organizativa no reconocido.")
        };
        return await query.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
    }
}
