using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class OrganizationTreeCatalogSqlTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task ScopedCatalogsPreservedUniquePositionsOriginsAndEffectiveAssignments()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var company = new Company { Code = "OC", Name = "Empresa" };
        var type = new OrganizationUnitType { Code = "OT", Name = "Tipo" };
        var position = new Position { Code = "OP", Name = "Posición compartida" };
        var vacant = new Position { Code = "OV", Name = "Vacante" };
        var labor = new LaborRole { Code = "OL", Name = "Rol laboral" };
        var people = Enumerable.Range(0, 5).Select(i => new Person { FirstName = $"Persona {i}", LastName = "Prueba", EmployeeNumber = $"OC-{i}" }).ToArray();
        var platform = new TechnicalPlatform { Code = "PL", Name = "Plataforma" };
        var application = new BusinessApplication { Code = "APP", Name = "Aplicación" };
        var agileRole = new AgileRole { Code = "AG", Name = "Rol Agile" };
        var tribe = new AgileTribe { Code = "TR", Name = "Tribe" };
        OrganizationUnit[] units;
        OrganizationUnitPosition[] pairs;
        Account[] accounts;
        PersonAgileRoleAssignment[] agileAssignments;
        TechnicalRole technicalRole;
        TechnicalPermission permission;
        var now = DateTimeOffset.UtcNow;
        await using (var db = fixture.CreateContext())
        {
            db.AddRange(company, type, position, vacant, labor, platform, application, agileRole, tribe);
            db.AddRange(people);
            await db.SaveChangesAsync();
            units = Enumerable.Range(0, 3).Select(i => new OrganizationUnit { Code = $"OU{i}", Name = $"Unidad {i}", CompanyId = company.Id, OrganizationUnitTypeId = type.Id }).ToArray();
            db.AddRange(units);
            await db.SaveChangesAsync();
            units[1].ParentOrganizationUnitId = units[0].Id;
            pairs = units.Select(unit => new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id })
                .Append(new OrganizationUnitPosition { OrganizationUnitId = units[0].Id, PositionId = vacant.Id }).ToArray();
            db.AddRange(pairs);
            await db.SaveChangesAsync();
            db.AddRange(Enumerable.Range(0, 5).Select(i => new PersonOrganizationalAssignment {
                PersonId = people[i].Id, OrganizationUnitPositionId = pairs[i == 1 ? 1 : i == 2 ? 2 : 0].Id,
                ValidFrom = i == 4 ? now.AddDays(1) : now.AddDays(-2), ValidTo = i == 3 ? now.AddDays(-1) : null,
            }));
            // Una Persona repetida no debe inflar la cantidad de ocupantes de la Posición.
            db.Add(new PersonOrganizationalAssignment { PersonId = people[0].Id, OrganizationUnitPositionId = pairs[0].Id, IsPrimary = false, ValidFrom = now.AddHours(-1) });
            db.Add(new PositionLaborRole { PositionId = position.Id, LaborRoleId = labor.Id });
            db.AddRange(new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = pairs[0].Id, LaborRoleId = labor.Id },
                new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = pairs[1].Id, LaborRoleId = labor.Id },
                new PersonAdditionalLaborRoleAssignment { PersonId = people[0].Id, LaborRoleId = labor.Id });
            var connection = new TechnicalConnection { Code = "CN", Name = "Conexión", TechnicalPlatformId = platform.Id };
            db.Add(connection);
            await db.SaveChangesAsync();
            var connector = new Connector { Code = "CO", Name = "Conector", TechnicalConnectionId = connection.Id };
            var resource = new TechnicalAccessResource { Code = "RES", BusinessApplicationId = application.Id, TechnicalConnectionId = connection.Id };
            db.AddRange(connector, resource);
            await db.SaveChangesAsync();
            db.Add(new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id });
            technicalRole = new TechnicalRole { MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, Code = "RT", Name = "Rol técnico", BusinessApplicationId = application.Id, ConnectorId = connector.Id };
            permission = new TechnicalPermission { Code = "PT", Name = "Permiso técnico", BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id };
            accounts = people.Select((person, i) => new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = $"cuenta{i}" }).ToArray();
            foreach (var account in accounts) account.NormalizeUsername();
            db.AddRange(technicalRole, permission);
            db.AddRange(accounts);
            await db.SaveChangesAsync();
            db.AddRange(accounts.Take(3).Select((account, i) => new AccountTechnicalRoleAssignment { AccountId = account.Id, TechnicalRoleId = technicalRole.Id,
                ObservedState = TechnicalAccessAssignmentStates.Present, SourceSummary = i == 1 ? "Origen B" : "Origen A" }));
            db.Add(new AccountTechnicalPermissionAssignment { AccountId = accounts[0].Id, TechnicalPermissionId = permission.Id,
                ObservedState = TechnicalAccessAssignmentStates.Present, SourceSummary = "Directo" });
            db.Add(new TechnicalRolePermission { TechnicalRoleId = technicalRole.Id, TechnicalPermissionId = permission.Id });
            db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = labor.Id, TechnicalRoleId = technicalRole.Id });
            db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = labor.Id, TechnicalPermissionId = permission.Id });
            db.Add(new AgileStructureRoleConfiguration { AgileRoleId = agileRole.Id, StructureType = "Tribe", TribeId = tribe.Id });
            agileAssignments = people.Select((person, i) => new PersonAgileRoleAssignment { PersonId = person.Id, AgileRoleId = agileRole.Id,
                TribeId = tribe.Id, StructureType = "Tribe", StartDate = i == 4 ? now.AddDays(1) : now.AddDays(-2), EndDate = i == 3 ? now.AddDays(-1) : null }).ToArray();
            db.AddRange(agileAssignments);
            await db.SaveChangesAsync();
        }
        await fixture.StartAsync(provider => {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new OrganizationTreeCatalogController(new OrganizationTreeCatalogService(db,
                new RelationshipPublicBoundaryService(db), new TechnicalAccessCatalogService(db), new AgileEnterpriseService(db, null!),
                new EffectiveAccessCalculationService(db)), new AgileEnterpriseService(db, null!));
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var scope = $"filter.organizationScopeType=organizationUnit&filter.organizationScopeId={units[0].PublicId}";
        async Task<JsonDocument> Read(string path, string suffix = "") {
            using var response = await fixture.Client.GetAsync($"api/organizationtree/{path}?{scope}{suffix}");
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, body);
            return JsonDocument.Parse(body);
        }
        using (var counts = await Read("counts")) {
            Assert.Equal(2, counts.RootElement.GetProperty("persons").GetInt32());
            Assert.Equal(2, counts.RootElement.GetProperty("accounts").GetInt32());
            Assert.Equal(1, counts.RootElement.GetProperty("positions").GetInt32());
            Assert.Equal(3, counts.RootElement.GetProperty("laborRoles").GetInt32());
            Assert.Equal(4, counts.RootElement.GetProperty("roles").GetInt32());
            Assert.Equal(8, counts.RootElement.GetProperty("permissions").GetInt32());
            Assert.Equal(2, counts.RootElement.GetProperty("tribes").GetInt32());
        }
        using (var direct = await Read("counts", "&filter.organizationScopeIncludeDescendants=false")) {
            Assert.Equal(1, direct.RootElement.GetProperty("persons").GetInt32());
            Assert.Equal(1, direct.RootElement.GetProperty("accounts").GetInt32());
            Assert.Equal(1, direct.RootElement.GetProperty("tribes").GetInt32());
        }
        using (var directAgile = await Read("agileassignments", "&filter.organizationScopeIncludeDescendants=false")) {
            Assert.Equal(1, directAgile.RootElement.GetProperty("total").GetInt32());
        }
        using (var payload = await Read("positions", "&pageSize=1&sortBy=persons&sortDir=desc")) {
            Assert.Equal(1, payload.RootElement.GetProperty("total").GetInt32());
            var item = Assert.Single(payload.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal(position.PublicId, item.GetProperty("definition").GetProperty("id").GetGuid());
            Assert.Equal(2, item.GetProperty("persons").GetInt32());
            Assert.False(item.TryGetProperty("pairId", out _));
        }
        using (var payload = await Read("positions", "&page=2&pageSize=1&sortBy=persons&sortDir=desc")) {
            Assert.Empty(payload.RootElement.GetProperty("items").EnumerateArray());
        }
        using (var payload = await Read("positions", $"&filter.entityId={position.PublicId}")) {
            Assert.Equal(position.PublicId, Assert.Single(payload.RootElement.GetProperty("items").EnumerateArray()).GetProperty("definition").GetProperty("id").GetGuid());
        }
        using (var payload = await Read("positions", $"&filter.entityId={vacant.PublicId}")) {
            Assert.Equal(0, payload.RootElement.GetProperty("total").GetInt32());
        }
        foreach (var (path, expectedTotal) in new[] { ("laborroles", 3), ("technicalroles", 4), ("technicalpermissions", 8), ("agileassignments", 2) }) {
            using var payload = await Read(path, "&pageSize=1");
            Assert.Equal(expectedTotal, payload.RootElement.GetProperty("total").GetInt32());
            Assert.Single(payload.RootElement.GetProperty("items").EnumerateArray());
        }
        using (var payload = await Read("laborroles", $"&filter.entityId={labor.PublicId}&filter.source=Unidad%20y%20posici%C3%B3n")) {
            Assert.Equal(1, payload.RootElement.GetProperty("total").GetInt32());
        }
        using (var payload = await Read("technicalroles", $"&filter.entityId={technicalRole.PublicId}&filter.source={Uri.EscapeDataString("Asignación adicional: Rol laboral")}")) {
            Assert.Equal(1, payload.RootElement.GetProperty("total").GetInt32());
        }
        using (var payload = await Read("technicalpermissions", "&search=Aplicación")) {
            Assert.Equal(8, payload.RootElement.GetProperty("total").GetInt32());
        }
        using (var payload = await Read("agileassignments", $"&filter.entityId={agileAssignments[2].PublicId}")) {
            Assert.Equal(0, payload.RootElement.GetProperty("total").GetInt32());
        }
        foreach (var path in new[] { "positions", "laborroles", "technicalroles", "technicalpermissions", "agileassignments" }) {
            using var response = await fixture.Client.GetAsync($"api/organizationtree/{path}?filter.organizationScopeType=invalid&filter.organizationScopeId={units[0].PublicId}");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            fixture.SetRole(null);
            using var unauthorized = await fixture.Client.GetAsync($"api/organizationtree/{path}?{scope}");
            Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
            fixture.SetRole(SysRoleCodes.SuperAdministrator);
        }
        await using (var db = fixture.CreateContext()) {
            var relationship = await db.BusinessApplicationConnectors.SingleAsync();
            relationship.IsDeleted = true;
            await db.SaveChangesAsync();
        }
        // La baja del vínculo de catálogo no reemplaza el cálculo canónico de acceso esperado.
        foreach (var (path, expectedTotal) in new[] { ("technicalroles", 4), ("technicalpermissions", 8) }) {
            using var payload = await Read(path);
            Assert.Equal(expectedTotal, payload.RootElement.GetProperty("total").GetInt32());
        }
        await using (var db = fixture.CreateContext()) {
            var accountQuery = await AccountOrganizationScopeQueries.ApplyAsync(db.Accounts.AsNoTracking(), db,
                new Dictionary<string, string> { [PersonOrganizationScopeQueries.TypeFilterName] = "organizationUnit", [PersonOrganizationScopeQueries.IdFilterName] = units[0].PublicId.ToString() }, now, default);
            Assert.Equal(accounts.Take(2).Select(account => account.PublicId).Order(), (await accountQuery.Select(account => account.PublicId).ToListAsync()).Order());
        }
    }
}
