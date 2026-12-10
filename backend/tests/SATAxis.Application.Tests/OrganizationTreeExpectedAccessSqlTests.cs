using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class OrganizationTreeExpectedAccessSqlTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task TechnicalTablesAndCountsUsedCanonicalExpectedOriginsWithoutRequiringObservedAccess()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var now = DateTimeOffset.UtcNow;
        var company = new Company { Code = "EX-C", Name = "Empresa" };
        var type = new OrganizationUnitType { Code = "EX-T", Name = "Tipo" };
        var position = new Position { Code = "EX-P", Name = "Puesto" };
        var general = new LaborRole { Code = "EX-L1", Name = "General" };
        var contextual = new LaborRole { Code = "EX-L2", Name = "Contextual" };
        var additional = new LaborRole { Code = "EX-L3", Name = "Adicional" };
        var outsideLabor = new LaborRole { Code = "EX-L4", Name = "Ajeno" };
        var application = new BusinessApplication { Code = "EX-A", Name = "Aplicación", Status = "Active" };
        var platform = new TechnicalPlatform { Code = "EX-PL", Name = "Plataforma" };
        var agileRole = new AgileRole { Code = "EX-AG", Name = "Rol Agile" };
        var tribe = new AgileTribe { Code = "EX-TR", Name = "Tribu" };
        var people = Enumerable.Range(0, 6).Select(i => new Person {
            EmployeeNumber = $"EX-{i}", FirstName = $"Persona {i}", LastName = "Prueba", EmploymentStatus = i == 5 ? "Inactive" : "Active",
        }).ToArray();
        OrganizationUnit[] units;
        TechnicalRole parent, child, observedOnly, outside;
        TechnicalPermission inherited, contextualPermission, manualPermission, observedPermission;
        PersonAdditionalLaborRoleAssignment additionalAssignment;
        PersonAgileRoleAssignment agileAssignment;
        AccountTechnicalPermissionAssignmentSource manualSource;
        await using (var db = fixture.CreateContext())
        {
            db.AddRange(company, type, position, general, contextual, additional, outsideLabor, application, platform, agileRole, tribe);
            db.AddRange(people);
            await db.SaveChangesAsync();
            units = Enumerable.Range(0, 3).Select(i => new OrganizationUnit {
                Code = $"EX-U{i}", Name = $"Unidad {i}", CompanyId = company.Id, OrganizationUnitTypeId = type.Id,
            }).ToArray();
            db.AddRange(units);
            await db.SaveChangesAsync();
            units[1].ParentOrganizationUnitId = units[0].Id;
            var pairs = units.Select(unit => new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = position.Id }).ToArray();
            db.AddRange(pairs);
            await db.SaveChangesAsync();
            db.AddRange(people.Select((person, i) => new PersonOrganizationalAssignment {
                PersonId = person.Id, OrganizationUnitPositionId = pairs[i == 1 ? 1 : i == 2 ? 2 : 0].Id,
                ValidFrom = i == 4 ? now.AddDays(1) : now.AddDays(-2), ValidTo = i == 3 ? now.AddDays(-1) : null,
            }));
            var connection = new TechnicalConnection { Code = "EX-CN", Name = "Conexión", TechnicalPlatformId = platform.Id };
            db.Add(connection);
            await db.SaveChangesAsync();
            var connector = new Connector { Code = "EX-CO", Name = "Conector", TechnicalConnectionId = connection.Id };
            var resource = new TechnicalAccessResource { Code = "EX-RES", TechnicalConnectionId = connection.Id, BusinessApplicationId = application.Id };
            db.AddRange(connector, resource);
            await db.SaveChangesAsync();
            db.Add(new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id });
            TechnicalRole Role(string code, string name) => new() { Code = code, Name = name, ConnectorId = connector.Id,
                BusinessApplicationId = application.Id, TechnicalAccessResourceId = resource.Id,
                MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement };
            TechnicalPermission Permission(string code, string name) => new() {
                Code = code, Name = name, ConnectorId = connector.Id, BusinessApplicationId = application.Id, TechnicalAccessResourceId = resource.Id,
            };
            parent = Role("EX-R1", "Rol padre"); child = Role("EX-R2", "Subrol");
            observedOnly = Role("EX-R3", "Sólo observado"); outside = Role("EX-R4", "Fuera del alcance");
            inherited = Permission("EX-P1", "Heredado"); contextualPermission = Permission("EX-P2", "Contextual");
            manualPermission = Permission("EX-P3", "Justificado"); observedPermission = Permission("EX-P4", "Sólo observado");
            var account = new Account { PersonId = people[1].Id, TechnicalPlatformId = platform.Id, Username = "ex-account" };
            account.NormalizeUsername();
            db.AddRange(parent, child, observedOnly, outside, inherited, contextualPermission, manualPermission, observedPermission, account);
            await db.SaveChangesAsync();
            additionalAssignment = new PersonAdditionalLaborRoleAssignment { PersonId = people[0].Id, LaborRoleId = additional.Id };
            agileAssignment = new PersonAgileRoleAssignment {
                PersonId = people[1].Id, AgileRoleId = agileRole.Id, TribeId = tribe.Id, StructureType = "Tribe", StartDate = now.AddDays(-1),
            };
            var configuration = new AgileStructureRoleConfiguration { AgileRoleId = agileRole.Id, TribeId = tribe.Id, StructureType = "Tribe" };
            var manualAssignment = new AccountTechnicalPermissionAssignment {
                AccountId = account.Id, TechnicalPermissionId = manualPermission.Id, ObservedState = TechnicalAccessAssignmentStates.Absent,
            };
            db.AddRange(additionalAssignment, agileAssignment, configuration, manualAssignment,
                new PositionLaborRole { PositionId = position.Id, LaborRoleId = general.Id },
                new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = pairs[0].Id, LaborRoleId = contextual.Id },
                new LaborRoleTechnicalRoleRequirement { LaborRoleId = general.Id, TechnicalRoleId = parent.Id },
                new LaborRoleTechnicalRoleRequirement { LaborRoleId = additional.Id, TechnicalRoleId = parent.Id },
                new LaborRoleTechnicalPermissionRequirement { LaborRoleId = contextual.Id, TechnicalPermissionId = contextualPermission.Id },
                new TechnicalRoleComposition { ReceivingTechnicalRoleId = parent.Id, ContributingTechnicalRoleId = child.Id },
                new TechnicalRolePermission { TechnicalRoleId = child.Id, TechnicalPermissionId = inherited.Id },
                new AccountTechnicalRoleAssignment { AccountId = account.Id, TechnicalRoleId = observedOnly.Id, ObservedState = TechnicalAccessAssignmentStates.Present, SourceSummary = "Observación" },
                new AccountTechnicalPermissionAssignment { AccountId = account.Id, TechnicalPermissionId = observedPermission.Id, ObservedState = TechnicalAccessAssignmentStates.Present, SourceSummary = "Observación" });
            // Sólo Personas fuera del alcance, con asignación vencida/futura o inactivas necesitan este Rol.
            db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = outsideLabor.Id, TechnicalRoleId = outside.Id });
            db.AddRange(people.Skip(2).Select(person => new PersonAdditionalLaborRoleAssignment { PersonId = person.Id, LaborRoleId = outsideLabor.Id }));
            await db.SaveChangesAsync();
            manualSource = new AccountTechnicalPermissionAssignmentSource {
                AccountTechnicalPermissionAssignmentId = manualAssignment.Id, SourceType = "Manual", SourceName = "Justificación vigente",
                SourceCategory = TechnicalAccessAssignmentSourceCategories.Justification,
                Status = TechnicalAccessAssignmentSourceStatuses.Active, ValidFrom = now.AddDays(-1),
            };
            db.AddRange(manualSource, new AgileStructureRoleTechnicalRole { AgileStructureRoleConfigurationId = configuration.Id, TechnicalRoleId = parent.Id });
            await db.SaveChangesAsync();
        }
        await fixture.StartAsync(provider => {
            var db = provider.GetRequiredService<SataxisDbContext>();
            var agile = new AgileEnterpriseService(db, null!);
            return new OrganizationTreeCatalogController(new OrganizationTreeCatalogService(db,
                new RelationshipPublicBoundaryService(db), new TechnicalAccessCatalogService(db), agile, new EffectiveAccessCalculationService(db)), agile);
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        var scope = $"filter.organizationScopeType=organizationUnit&filter.organizationScopeId={units[0].PublicId}";
        async Task<JsonDocument> Read(string path, string suffix = "") {
            using var response = await fixture.Client.GetAsync($"api/organizationtree/{path}?{scope}{suffix}");
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, body);
            return JsonDocument.Parse(body);
        }
        async Task Check(int roles, int permissions) {
            using var counts = await Read("counts");
            Assert.Equal(roles, counts.RootElement.GetProperty("roles").GetInt32());
            Assert.Equal(permissions, counts.RootElement.GetProperty("permissions").GetInt32());
            foreach (var (path, total) in new[] { ("technicalroles", roles), ("technicalpermissions", permissions) }) {
                using var table = await Read(path, "&pageSize=1000&sortBy=source&sortDir=asc");
                Assert.Equal(total, table.RootElement.GetProperty("total").GetInt32());
                var items = table.RootElement.GetProperty("items").EnumerateArray().ToArray();
                Assert.Equal(total, items.Length);
                Assert.Equal(total, items.Select(item => (item.GetProperty("definition").GetProperty("access").GetProperty("id").GetGuid(), item.GetProperty("source").GetString())).Distinct().Count());
                Assert.DoesNotContain(items, item => item.GetProperty("source").GetString()!.Contains("Observación"));
                Assert.DoesNotContain(items, item => item.GetProperty("definition").GetProperty("access").GetProperty("id").GetGuid() == observedOnly.PublicId
                    || item.GetProperty("definition").GetProperty("access").GetProperty("id").GetGuid() == observedPermission.PublicId
                    || item.GetProperty("definition").GetProperty("access").GetProperty("id").GetGuid() == outside.PublicId);
            }
        }
        await Check(6, 5);
        using (var counts = await Read("counts")) {
            Assert.Equal(3, counts.RootElement.GetProperty("persons").GetInt32());
            Assert.Equal(1, counts.RootElement.GetProperty("accounts").GetInt32());
        }
        using (var table = await Read("technicalroles", $"&filter.entityId={parent.PublicId}&filter.source={Uri.EscapeDataString("Asignación adicional: Adicional")}")) {
            Assert.Equal(1, table.RootElement.GetProperty("total").GetInt32());
        }
        using (var page1 = await Read("technicalpermissions", "&pageSize=1&sortBy=source&sortDir=asc"))
        using (var page2 = await Read("technicalpermissions", "&page=2&pageSize=1&sortBy=source&sortDir=asc")) {
            Assert.NotEqual(page1.RootElement.GetProperty("items")[0].GetProperty("source").GetString(), page2.RootElement.GetProperty("items")[0].GetProperty("source").GetString());
        }
        await using (var db = fixture.CreateContext()) {
            (await db.PersonAdditionalLaborRoleAssignments.SingleAsync(x => x.Id == additionalAssignment.Id)).Status = "Inactive";
            (await db.PersonAgileRoleAssignments.SingleAsync(x => x.Id == agileAssignment.Id)).EndDate = now.AddHours(-1);
            var source = await db.AccountTechnicalPermissionAssignmentSources.SingleAsync(x => x.Id == manualSource.Id);
            source.ClosedAt = now; source.Status = TechnicalAccessAssignmentSourceStatuses.Closed;
            await db.SaveChangesAsync();
        }
        await Check(2, 2);
        await using (var db = fixture.CreateContext()) {
            (await db.BusinessApplications.SingleAsync(x => x.Id == application.Id)).Status = "Inactive";
            await db.SaveChangesAsync();
        }
        await Check(0, 0);
    }
}
