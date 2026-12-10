using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class PersonDefinitionDependencies
{
    internal static async Task<string> CreationAsync(SataxisDbContext db, CreateIntegralPersonRequest request, CancellationToken ct,
        IReadOnlyList<AcceptedLogicalAccountDecision>? accountDecisions = null)
    {
        var pairs = request.OrganizationalAssignments?.Select(x => x.OrganizationUnitPositionId).ToArray() ?? [];
        var roles = request.LaborRoleIds?.ToArray() ?? [];
        var agile = request.AgileRoleAssignments ?? [];
        var roleIds = agile.Select(x => x.AgileRoleId).ToArray();
        var structures = agile.Select(x => x.StructureId).ToArray();
        var dependencies = JsonSerializer.Serialize(new {
            Company = await Rows(db.Companies.Where(x => x.PublicId == request.Person.CompanyId), ct),
            CostCenter = await Rows(db.CostCenters.Where(x => x.PublicId == request.Person.CostCenterId), ct),
            Assignments = await AssignmentParentsAsync(db, pairs, roles, ct),
            AgileRoles = await Rows(db.AgileRoles.Where(x => roleIds.Contains(x.PublicId)), ct),
            Tribes = await Rows(db.AgileTribes.Where(x => structures.Contains(x.PublicId)), ct),
            Squads = await Rows(db.AgileSquads.Where(x => structures.Contains(x.PublicId)), ct),
            Chapters = await Rows(db.AgileChapters.Where(x => structures.Contains(x.PublicId)), ct),
            Guilds = await Rows(db.AgileGuilds.Where(x => structures.Contains(x.PublicId)), ct),
            Configurations = await Rows(db.AgileStructureRoleConfigurations.Where(x => x.AgileRole != null
                && roleIds.Contains(x.AgileRole.PublicId)), ct)
        });
        if (accountDecisions is null) return dependencies;
        var definition = System.Text.Json.Nodes.JsonNode.Parse(dependencies)!.AsObject();
        definition["LogicalAccountDecisions"] = JsonSerializer.SerializeToNode(accountDecisions);
        return definition.ToJsonString();
    }

    internal static IReadOnlyList<AcceptedLogicalAccountDecision>? ReadCreationAccountDecisions(string modelDefinition)
    {
        using var document = JsonDocument.Parse(modelDefinition);
        return document.RootElement.TryGetProperty("LogicalAccountDecisions", out var rows)
            ? rows.Deserialize<AcceptedLogicalAccountDecision[]>() : null;
    }

    internal static async Task<string> AssignmentAsync(SataxisDbContext db, long personId,
        Guid? pairId, Guid? roleId, CancellationToken ct) => JsonSerializer.Serialize(new {
            Parents = await AssignmentParentsAsync(db, pairId.HasValue ? [pairId.Value] : [], roleId.HasValue ? [roleId.Value] : [], ct),
            Organizational = await Rows(db.PersonOrganizationalAssignments.Where(x => x.PersonId == personId), ct),
            Additional = await Rows(db.PersonAdditionalLaborRoleAssignments.Where(x => x.PersonId == personId), ct),
            Agile = await Rows(db.PersonAgileRoleAssignments.Where(x => x.PersonId == personId), ct)
        });

    private static async Task<string> AssignmentParentsAsync(SataxisDbContext db, Guid[] pairIds, Guid[] roleIds, CancellationToken ct)
    {
        var pairs = db.OrganizationUnitPositions.Where(x => pairIds.Contains(x.PublicId));
        var units = pairs.Select(x => x.OrganizationUnitId);
        var positions = pairs.Select(x => x.PositionId);
        return JsonSerializer.Serialize(new {
            Pairs = await Rows(pairs, ct), Units = await Rows(db.OrganizationUnits.Where(x => units.Contains(x.Id)), ct),
            Positions = await Rows(db.Positions.Where(x => positions.Contains(x.Id)), ct),
            LaborRoles = await Rows(db.LaborRoles.Where(x => roleIds.Contains(x.PublicId)), ct),
            ContextualRoles = await db.OrganizationUnitPositionLaborRoles.AsNoTracking().Where(x => pairIds.Contains(x.OrganizationUnitPosition!.PublicId))
                .OrderBy(x => x.OrganizationUnitPositionId).ThenBy(x => x.LaborRoleId)
                .Select(x => new { x.OrganizationUnitPositionId, x.LaborRoleId, x.RowVersion }).ToArrayAsync(ct),
            PositionRoles = await Rows(db.PositionLaborRoles.Where(x => positions.Contains(x.PositionId)), ct)
        });
    }

    private static async Task<object[]> Rows<T>(IQueryable<T> query, CancellationToken ct) where T : PublicEntity
    {
        var rows = await query.AsNoTracking().OrderBy(x => x.Id).Select(x => new { x.Id, x.PublicId, x.RowVersion }).ToArrayAsync(ct);
        return rows.Cast<object>().ToArray();
    }
}
