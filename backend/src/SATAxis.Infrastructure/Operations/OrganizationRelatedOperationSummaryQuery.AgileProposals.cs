using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static partial class OrganizationRelatedOperationSummaryQuery
{
    private sealed record AgileReference(string? StructureType, long StructureId, long? TribeId, long? SquadId,
        long? ChapterId, long? GuildId, long AgileRoleId, bool IsDeleted, long[]? BusinessProcessIds);

    private static async Task AddAgileProposalsAsync(SataxisDbContext db, string type, IReadOnlyDictionary<long, Guid> owners,
        Proposal[] proposals, List<ProposalLink> links, CancellationToken ct)
    {
        var kind = type switch { nameof(AgileTribe) => "Tribe", nameof(AgileSquad) => "Squad",
            nameof(AgileChapter) => "Chapter", nameof(AgileGuild) => "Guild", _ => null };
        if (kind is null && type is not (nameof(AgileRole) or nameof(AgileStructureRoleConfiguration) or nameof(BusinessProcess))) return;
        var configurations = type == nameof(AgileStructureRoleConfiguration)
            ? await db.AgileStructureRoleConfigurations.IgnoreQueryFilters().AsNoTracking().Where(item => owners.Keys.Contains(item.Id))
                .Select(item => new { item.Id, item.StructureType, item.StructureId, item.AgileRoleId }).ToArrayAsync(ct) : [];
        void Link(Proposal proposal, long id, string label)
        {
            if (owners.ContainsKey(id) && !(type == proposal.EntityType && id == proposal.EntityId)) links.Add(new(id, proposal, label));
        }
        static long? StructureId(AgileReference reference) => reference.StructureType switch
        { "Tribe" => reference.TribeId, "Squad" => reference.SquadId, "Chapter" => reference.ChapterId,
            "Guild" => reference.GuildId, _ => null };
        void Assignment(Proposal proposal, AgileReference reference, string label)
        {
            var structureId = StructureId(reference) ?? reference.StructureId;
            if (kind is not null && kind == reference.StructureType) Link(proposal, structureId, label);
            if (type == nameof(AgileRole)) Link(proposal, reference.AgileRoleId, label);
            if (type == nameof(AgileStructureRoleConfiguration))
                foreach (var configuration in configurations.Where(item => item.AgileRoleId == reference.AgileRoleId
                    && item.StructureType == reference.StructureType && item.StructureId == structureId)) Link(proposal, configuration.Id, label);
        }
        var integral = new List<(Proposal Proposal, CreateIntegralPersonAgileRoleAssignmentRequest Assignment)>();
        foreach (var proposal in proposals)
        {
            if (proposal.EntityType == nameof(PersonAgileRoleAssignment)
                || type != nameof(AgileStructureRoleConfiguration) && proposal.EntityType == nameof(AgileStructureRoleConfiguration))
            {
                var before = Read<AgileReference>(proposal.Before);
                var after = Read<AgileReference>(proposal.After);
                var label = proposal.EntityType == nameof(PersonAgileRoleAssignment) ? "Asignación Agile" : "Configuración de Rol Agile";
                if (before is not null) Assignment(proposal, before, label);
                if (after is not null) Assignment(proposal, after, label);
            }
            if (type == nameof(AgileTribe) && proposal.EntityType == nameof(AgileSquad)
                && proposal.OperationType != ExecutionOperationTypes.Delete
                && RelatedProposalVisibility.OnlyProperty(proposal.Before, proposal.After, "TribeId"))
            {
                var before = Read<AgileReference>(proposal.Before);
                var after = Read<AgileReference>(proposal.After);
                var from = before?.IsDeleted == true ? null : before?.TribeId;
                var to = after?.IsDeleted == true ? null : after?.TribeId;
                if (from != to) { if (from.HasValue) Link(proposal, from.Value, "Squad"); if (to.HasValue) Link(proposal, to.Value, "Squad"); }
            }
            if (type == nameof(BusinessProcess) && proposal.EntityType == nameof(AgileTribe)
                && proposal.OperationType != ExecutionOperationTypes.Delete
                && RelatedProposalVisibility.OnlyProperty(proposal.Before, proposal.After, "BusinessProcessIds"))
            {
                var before = Read<AgileReference>(proposal.Before);
                var after = Read<AgileReference>(proposal.After);
                foreach (var id in Changed(before?.IsDeleted == true ? [] : before?.BusinessProcessIds,
                    after?.IsDeleted == true ? [] : after?.BusinessProcessIds)) Link(proposal, id, "Tribe");
            }
            if (proposal.EntityType == nameof(Person) && Read<ProposalPayload>(proposal.Payload)?.OperationVariant == PersonDefinitionModelCommand.Creation)
                foreach (var assignment in Read<CreateIntegralPersonRequest>(proposal.After)?.AgileRoleAssignments ?? []) integral.Add((proposal, assignment));
        }
        if (integral.Count == 0 || type == nameof(BusinessProcess)) return;
        var roleIds = integral.Select(item => item.Assignment.AgileRoleId).Distinct().ToArray();
        var roles = await db.AgileRoles.IgnoreQueryFilters().AsNoTracking().Where(role => roleIds.Contains(role.PublicId))
            .Select(role => new { role.Id, role.PublicId }).ToDictionaryAsync(role => role.PublicId, role => role.Id, ct);
        foreach (var family in integral.GroupBy(item => item.Assignment.StructureType))
        {
            var ids = family.Select(item => item.Assignment.StructureId).Distinct().ToArray();
            var entityType = family.Key switch { "Tribe" => nameof(AgileTribe), "Squad" => nameof(AgileSquad),
                "Chapter" => nameof(AgileChapter), "Guild" => nameof(AgileGuild), _ => null };
            if (entityType is null) continue;
            var structures = await PublicStructureIdsAsync(db, entityType, ids, ct);
            foreach (var item in family)
                if (structures.TryGetValue(item.Assignment.StructureId, out var structureId) && roles.TryGetValue(item.Assignment.AgileRoleId, out var roleId))
                    Assignment(item.Proposal, new(family.Key, structureId, null, null, null, null, roleId, false, null), "Asignación Agile");
        }
    }

    private static Task<Dictionary<Guid, long>> PublicStructureIdsAsync(SataxisDbContext db, string type, Guid[] ids, CancellationToken ct)
        => type switch
        {
            nameof(AgileTribe) => db.AgileTribes.IgnoreQueryFilters().Where(x => ids.Contains(x.PublicId)).ToDictionaryAsync(x => x.PublicId, x => x.Id, ct),
            nameof(AgileSquad) => db.AgileSquads.IgnoreQueryFilters().Where(x => ids.Contains(x.PublicId)).ToDictionaryAsync(x => x.PublicId, x => x.Id, ct),
            nameof(AgileChapter) => db.AgileChapters.IgnoreQueryFilters().Where(x => ids.Contains(x.PublicId)).ToDictionaryAsync(x => x.PublicId, x => x.Id, ct),
            _ => db.AgileGuilds.IgnoreQueryFilters().Where(x => ids.Contains(x.PublicId)).ToDictionaryAsync(x => x.PublicId, x => x.Id, ct)
        };
}
