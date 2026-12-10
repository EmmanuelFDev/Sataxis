using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AgileCatalogAndOrganizationScopeCountOnlyTheEffectiveAssignments()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var tribe = await db.AgileTribes.SingleAsync();
        var firstSquad = await db.AgileSquads.SingleAsync();
        var role = await db.AgileRoles.SingleAsync();
        var people = await db.Persons.Where(x => x.EmployeeNumber == "P2" || x.EmployeeNumber == "P3")
            .OrderBy(x => x.EmployeeNumber).ToArrayAsync();
        var now = DateTimeOffset.UtcNow;
        var boundary = now.AddHours(2);
        var secondSquad = new AgileSquad { Code = "SEGUNDO", Name = "Segundo Squad", TribeId = tribe.Id };
        var unitType = new OrganizationUnitType { Code = "UNIT-TYPE", Name = "Tipo" };
        var position = new Position { Code = "POS", Name = "Posición" };
        db.AddRange(secondSquad, unitType, position);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "UNIT", Name = "Unidad", OrganizationUnitTypeId = unitType.Id };
        db.Add(unit);
        await db.SaveChangesAsync();
        var pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id };
        db.Add(pair);
        await db.SaveChangesAsync();
        db.AddRange(people.Select(x => new PersonOrganizationalAssignment
        {
            PersonId = x.Id, OrganizationUnitPositionId = pair.Id, IsPrimary = true, ValidFrom = now.AddHours(-1)
        }));
        db.AddRange(
            new AgileStructureRoleConfiguration { StructureType = "Squad", SquadId = firstSquad.Id, AgileRoleId = role.Id, ValidTo = boundary },
            new AgileStructureRoleConfiguration { StructureType = "Squad", SquadId = secondSquad.Id, AgileRoleId = role.Id, ValidFrom = boundary },
            new PersonAgileRoleAssignment { StructureType = "Squad", SquadId = firstSquad.Id, AgileRoleId = role.Id,
                PersonId = people[0].Id, StartDate = now.AddHours(-1), AssignmentMode = "Permanente", Status = "Activo" },
            new PersonAgileRoleAssignment { StructureType = "Squad", SquadId = secondSquad.Id, AgileRoleId = role.Id,
                PersonId = people[1].Id, StartDate = now.AddHours(-1), AssignmentMode = "Permanente", Status = "Activo" });
        await db.SaveChangesAsync();

        var service = Service(db);
        var squads = await service.SearchStructuresAsync("Squad", null, 1, 10);
        Assert.Equal(1, squads.Items.Single(x => x.Id == firstSquad.PublicId).MemberCount);
        Assert.Equal(0, squads.Items.Single(x => x.Id == secondSquad.PublicId).MemberCount);
        Assert.Equal(1, (await service.GetStructureAsync("Tribe", tribe.PublicId))!.MemberCount);
        Assert.Equal(1, Assert.Single((await service.SearchRolesAsync(null, 1, 10)).Items).AssignedPeople);
        Assert.Equal(0, Assert.Single((await service.SearchStructureRoleConfigurationsAsync("Squad", secondSquad.PublicId,
            role.PublicId, null, 1, 10)).Items).AssignedPeople);

        var scoped = await service.SearchOrganizationAssignmentsAsync(new("organizationUnit", unit.PublicId));
        Assert.Equal(1, scoped.Total);
        Assert.Equal(people[0].PublicId, Assert.Single(scoped.Items).PersonId);
        var managed = await service.SearchPersonAgileRoleAssignmentsAsync(null, "Squad", secondSquad.PublicId, null, 1, 10);
        Assert.Equal(people[1].PublicId, Assert.Single(managed.Items).PersonId);

        var lookups = new EnterpriseLookupService(db);
        var certification = new CertificationScopeResolver(db, lookups);
        var definition = new CertificationScopeDefinition(
            CertificationScopeOrientations.OrganizationalToTechnical,
            new CertificationOrganizationalSelection(false, [new CertificationOrganizationalDimension("Tribe", [tribe.PublicId])]),
            new CertificationTechnicalSelection(true));
        Assert.Equal(people[0].Id, Assert.Single((await certification.ResolveDefinitionAsync(definition)).PersonIds));

        var before = await AgileEffectiveAssignmentQuery.At(db, boundary.AddTicks(-1)).Select(x => x.PersonId).ToArrayAsync();
        var at = await AgileEffectiveAssignmentQuery.At(db, boundary).Select(x => x.PersonId).ToArrayAsync();
        Assert.Equal(people[0].Id, Assert.Single(before));
        Assert.Equal(people[1].Id, Assert.Single(at));

        tribe.EndDate = now.AddMinutes(-1);
        await db.SaveChangesAsync();
        Assert.Equal(0, (await service.GetStructureAsync("Squad", firstSquad.PublicId))!.MemberCount);
        Assert.Empty((await service.SearchOrganizationAssignmentsAsync(new("organizationUnit", unit.PublicId))).Items);
        var governance = new AgileGovernanceStore(db);
        Assert.Equal(0, (await governance.GetDashboardCountersAsync()).AssignedPeople);
        Assert.Single(await governance.QueryAsync(AgileReadModel.CompatibleRoles,
            new Dictionary<string, object?> { ["@structureType"] = "Squad", ["@structureCode"] = secondSquad.Code }));
        Assert.Empty((await lookups.SearchByInternalIdsAsync("agile-squads", null, 1, 10, activeOnly: true)).Items);
        Assert.Single((await lookups.SearchByInternalIdsAsync("agile-chapters", null, 1, 10, activeOnly: true)).Items);
        Assert.Empty((await certification.SearchOptionsAsync(new CertificationScopeOptionsRequest("Squad", null, 1, 10, null))).Items);
        Assert.Empty(await certification.GetOptionsByIdsAsync("Squad", [firstSquad.PublicId]));
    }
}
