using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class OrganizationTreeUniquePositionsSqlTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task UniquePositionsCountDistinctScopedPeopleBeforeFilteringSortingAndPaging()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var company = new Company { Code = "UP", Name = "Empresa" };
        var type = new OrganizationUnitType { Code = "UP", Name = "Área" };
        var shared = new Position { Code = "UP-A", Name = "Analista" };
        var sameName = new Position { Code = "UP-B", Name = "Analista", Status = "Inactive" };
        var vacant = new Position { Code = "UP-V", Name = "Vacante" };
        var outsideOnly = new Position { Code = "UP-O", Name = "Externa" };
        var futureOnly = new Position { Code = "UP-F", Name = "Futura" };
        var expiredOnly = new Position { Code = "UP-E", Name = "Vencida" };
        var people = Enumerable.Range(0, 4).Select(i => new Person {
            FirstName = $"Persona {i}", LastName = "Prueba", EmployeeNumber = $"UP-{i}",
        }).ToArray();
        OrganizationUnit root, child, outside;
        var now = DateTimeOffset.UtcNow;
        await using (var db = fixture.CreateContext())
        {
            db.AddRange(company, type, shared, sameName, vacant, outsideOnly, futureOnly, expiredOnly);
            db.AddRange(people);
            await db.SaveChangesAsync();
            root = new() { Code = "UP-R", Name = "Raíz", CompanyId = company.Id, OrganizationUnitTypeId = type.Id };
            child = new() { Code = "UP-C", Name = "Hija", CompanyId = company.Id, OrganizationUnitTypeId = type.Id };
            outside = new() { Code = "UP-X", Name = "Otra", CompanyId = company.Id, OrganizationUnitTypeId = type.Id };
            db.AddRange(root, child, outside);
            await db.SaveChangesAsync();
            child.ParentOrganizationUnitId = root.Id;
            var pairs = new[] {
                new OrganizationUnitPosition { OrganizationUnitId = root.Id, PositionId = shared.Id },
                new OrganizationUnitPosition { OrganizationUnitId = child.Id, PositionId = shared.Id },
                new OrganizationUnitPosition { OrganizationUnitId = child.Id, PositionId = sameName.Id },
                new OrganizationUnitPosition { OrganizationUnitId = root.Id, PositionId = vacant.Id },
                new OrganizationUnitPosition { OrganizationUnitId = outside.Id, PositionId = outsideOnly.Id },
                new OrganizationUnitPosition { OrganizationUnitId = root.Id, PositionId = futureOnly.Id },
                new OrganizationUnitPosition { OrganizationUnitId = root.Id, PositionId = expiredOnly.Id },
                new OrganizationUnitPosition { OrganizationUnitId = outside.Id, PositionId = shared.Id },
            };
            db.AddRange(pairs);
            await db.SaveChangesAsync();
            db.AddRange(
                Assignment(people[0], pairs[0]), Assignment(people[0], pairs[1]),
                Assignment(people[0], pairs[0]), Assignment(people[1], pairs[1]),
                Assignment(people[1], pairs[2]), Assignment(people[2], pairs[4]),
                Assignment(people[3], pairs[7]),
                new PersonOrganizationalAssignment { PersonId = people[2].Id, OrganizationUnitPositionId = pairs[5].Id, ValidFrom = now.AddDays(1) },
                new PersonOrganizationalAssignment { PersonId = people[2].Id, OrganizationUnitPositionId = pairs[6].Id, ValidFrom = now.AddDays(-2), ValidTo = now.AddDays(-1) });
            await db.SaveChangesAsync();
            PersonOrganizationalAssignment Assignment(Person person, OrganizationUnitPosition pair)
                => new() { PersonId = person.Id, OrganizationUnitPositionId = pair.Id, IsPrimary = false, ValidFrom = now.AddDays(-2) };
        }
        await fixture.StartAsync(provider => {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var agile = new AgileEnterpriseService(db, null!);
            return new OrganizationTreeCatalogController(new OrganizationTreeCatalogService(db,
                new RelationshipPublicBoundaryService(db), new TechnicalAccessCatalogService(db), agile,
                new EffectiveAccessCalculationService(db)), agile);
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        async Task<JsonDocument> Read(string endpoint, Guid scope, string suffix = "", string scopeType = "organizationUnit") {
            using var response = await fixture.Client.GetAsync($"api/organizationtree/{endpoint}?filter.organizationScopeType={scopeType}&filter.organizationScopeId={scope}{suffix}");
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, body);
            return JsonDocument.Parse(body);
        }
        using (var counts = await Read("counts", root.PublicId)) Assert.Equal(2, counts.RootElement.GetProperty("positions").GetInt32());
        using (var page = await Read("positions", root.PublicId, "&pageSize=1&sortBy=persons&sortDir=desc")) {
            Assert.Equal(2, page.RootElement.GetProperty("total").GetInt32());
            var row = Assert.Single(page.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal(shared.PublicId, row.GetProperty("definition").GetProperty("id").GetGuid());
            Assert.Equal(2, row.GetProperty("persons").GetInt32());
            Assert.False(row.TryGetProperty("organizationUnitId", out _));
        }
        using (var page = await Read("positions", root.PublicId, "&page=2&pageSize=1&sortBy=persons&sortDir=desc")) {
            var row = Assert.Single(page.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal(sameName.PublicId, row.GetProperty("definition").GetProperty("id").GetGuid());
            Assert.Equal(1, row.GetProperty("persons").GetInt32());
        }
        using (var page = await Read("positions", root.PublicId, "&sortBy=name&sortDir=asc")) {
            Assert.Equal(new[] { shared.PublicId, sameName.PublicId }, page.RootElement.GetProperty("items").EnumerateArray()
                .Select(row => row.GetProperty("definition").GetProperty("id").GetGuid()));
        }
        using (var page = await Read("positions", root.PublicId, "&filter.status=Inactive&search=UP-B")) {
            Assert.Equal(sameName.PublicId, Assert.Single(page.RootElement.GetProperty("items").EnumerateArray()).GetProperty("definition").GetProperty("id").GetGuid());
        }
        foreach (var position in new[] { vacant, outsideOnly, futureOnly, expiredOnly }) {
            using var page = await Read("positions", root.PublicId, $"&filter.entityId={position.PublicId}");
            Assert.Equal(0, page.RootElement.GetProperty("total").GetInt32());
        }
        using (var page = await Read("positions", child.PublicId, $"&filter.entityId={shared.PublicId}"))
            Assert.Equal(2, Assert.Single(page.RootElement.GetProperty("items").EnumerateArray()).GetProperty("persons").GetInt32());
        using (var page = await Read("positions", company.PublicId, "", "company")) {
            Assert.Equal(3, page.RootElement.GetProperty("total").GetInt32());
            var row = Assert.Single(page.RootElement.GetProperty("items").EnumerateArray().Where(row => row.GetProperty("definition").GetProperty("id").GetGuid() == shared.PublicId));
            Assert.Equal(3, row.GetProperty("persons").GetInt32());
        }
    }
}
