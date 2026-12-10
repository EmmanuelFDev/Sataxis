using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualBasic.FileIO;
using SATAxis.Api.Controllers;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AgileCatalogSortingSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task SixReportsApplyColumnFiltersBeforeTotalsPagesAndCompleteExport()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "America/Argentina/Buenos_Aires" });
        var technicalRole = new TechnicalRole { Code = "ORDEN-TECNICO", Name = "Rol contenedor", MaterializationMode = TechnicalRoleMaterializationModes.LogicalContainer };
        db.Add(technicalRole);
        await db.SaveChangesAsync();
        var agileRoleId = await db.AgileRoles.Where(role => role.Code == "ORDEN-ROL-2").Select(role => role.Id).SingleAsync();
        var configuredId = await db.AgileStructureRoleConfigurations.Where(configuration => configuration.AgileRoleId == agileRoleId && configuration.StructureType == "Tribe")
            .OrderBy(configuration => configuration.Id).Select(configuration => configuration.Id).FirstAsync();
        db.Add(new AgileStructureRoleTechnicalRole { AgileStructureRoleConfigurationId = configuredId, TechnicalRoleId = technicalRole.Id });
        await db.SaveChangesAsync();
        var directory = Path.Combine(Path.GetTempPath(), "SATAxisAgileReports_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = directory }).Build());
            var service = new ReportService(db, artifactStore: store,
                currentSysUser: await ReportSourceTestActor.CreateAsync(db, "LIST_AGILE_OVERVIEW", "LIST_AGILE_ROLES"));
            foreach (var kind in new[] { "TRIBES", "SQUADS", "CHAPTERS", "GUILDS", "ROLES", "ROLE_CONFIGURATIONS" })
            {
                var code = "LIST_AGILE_" + kind;
                var configuration = kind == "ROLE_CONFIGURATIONS";
                var filter = new Dictionary<string, string>
                {
                    [configuration ? "field_codigo_rol_agile" : "column_nombre"] = configuration ? "ORDEN-ROL-2" : "Alfa",
                    ["selectedColumns"] = configuration ? "codigo_rol_agile,rol_agile,estructura,identidades_vigentes,acceso_tecnico" : "codigo,nombre,identidades_vigentes",
                    ["sortBy"] = configuration ? "estructura" : "codigo", ["sortDir"] = "desc"
                };
                if (configuration) filter["structureType"] = "Tribe";
                var json = JsonSerializer.Serialize(filter);
                var first = await service.QueryAsync(new(code, FiltersJson: json, PageSize: 1));
                Assert.Equal(configuration ? 3 : 2, first.Total);
                Assert.Equal(first.Total.ToString(), first.Kpis["Filas"]);
                var all = new List<IReadOnlyDictionary<string, string>>();
                for (var page = 1; page <= first.Total; page++)
                    all.Add(Assert.Single((await service.QueryAsync(new(code, FiltersJson: json, Page: page, PageSize: 1))).Items));
                if (!configuration)
                {
                    Assert.All(all, row => Assert.Equal("Alfa", row["nombre"]));
                    Assert.EndsWith("-3", all[0]["codigo"]);
                    Assert.EndsWith("-1", all[1]["codigo"]);
                }
                else Assert.All(all, row => Assert.Equal("ORDEN-ROL-2", row["codigo_rol_agile"]));
                var exported = await service.GenerateAsync(new(code, "CSV", FiltersJson: json));
                var run = await db.ReportRuns.SingleAsync(run => run.PublicId == exported.Id);
                Assert.True(exported.Status == "Completed", run.Error);
                await using var content = await service.OpenRunContentAsync(run.PublicId);
                using var parser = new TextFieldParser(content!);
                parser.SetDelimiters(";"); parser.HasFieldsEnclosedInQuotes = true;
                Assert.NotNull(parser.ReadFields());
                var rows = new List<string[]>();
                while (!parser.EndOfData) rows.Add(parser.ReadFields()!);
                Assert.Equal(all.Count, rows.Count);
                var columns = filter["selectedColumns"].Split(',');
                for (var row = 0; row < all.Count; row++)
                    Assert.Equal(columns.Select(column => all[row][column]), rows[row]);
                if (configuration)
                {
                    filter["sortBy"] = "acceso_tecnico";
                    Assert.Equal("Ninguno", Assert.Single((await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filter), PageSize: 1))).Items)["acceso_tecnico"]);
                    filter["sortDir"] = "asc";
                    Assert.Equal("1 rol", Assert.Single((await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filter), PageSize: 1))).Items)["acceso_tecnico"]);
                    filter["field_acceso_tecnico"] = "1 rol";
                    Assert.Equal(1, (await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filter)))).Total);
                }
                filter[configuration ? "field_codigo_rol_agile" : "column_nombre"] = "No existe";
                Assert.Equal(0, (await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filter)))).Total);
            }
            var counted = await service.QueryAsync(new("LIST_AGILE_ROLES", FiltersJson: JsonSerializer.Serialize(new
                { field_identidades_vigentes = "2", selectedColumns = "codigo,identidades_vigentes", sortBy = "identidades_vigentes", sortDir = "desc" }), PageSize: 1));
            Assert.Equal(1,counted.Total);
            Assert.Equal("ORDEN-ROL-3",Assert.Single(counted.Items)["codigo"]);
            Assert.Equal("2",counted.Items[0]["identidades_vigentes"]);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SixCatalogsSortBeforePaginationAndKeepFiltersAndStableTies()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var processId = await SeedAsync(fixture);
        await fixture.StartAsync(provider =>
        {
            var db = provider.GetRequiredService<SataxisDbContext>();
            return new AgileEnterpriseController(new AgileEnterpriseService(db,
                new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: PartialUpdateSqlFixture.Audit(db))));
        });
        fixture.SetRole(SysRoleCodes.SuperAdministrator);

        foreach (var kind in new[] { "tribes", "squads", "chapters", "guilds" })
        {
            var route = $"/api/agile/{kind}";
            var baseline = await ItemsAsync(fixture, route, "pageSize=100");
            Assert.Equal(4, baseline.Length);
            Assert.Equal("Ana Actual", baseline.Single(row => Text(row, "code").EndsWith("-2")).GetProperty("ownerName").GetString());
            Assert.Contains(baseline, row => row.GetProperty("memberCount").GetInt32() == 2);
            Assert.Contains(baseline, row => row.GetProperty("memberCount").GetInt32() == 10);
            await AssertSortAsync(fixture, route, baseline, "name", "name");
            await AssertSortAsync(fixture, route, baseline, "code", "code");
            await AssertSortAsync(fixture, route, baseline, "ownerName", "ownerName", emptyLast: true);
            if (kind == "squads")
            {
                foreach (var field in new[] { "productOwnerName", "technicalLeadName", "functionalOwnerName" })
                    await AssertSortAsync(fixture, route, baseline, field, field, emptyLast: true);
                Assert.Equal("Ana Actual", Text(baseline.Single(row => Text(row, "code").EndsWith("-0")), "technicalLeadName"));
                Assert.Equal("Ana Actual", Text(baseline.Single(row => Text(row, "code").EndsWith("-3")), "functionalOwnerName"));
            }
            await AssertSortAsync(fixture, route, baseline, "memberCount", "memberCount", numeric: true);
            await AssertSortAsync(fixture, route, baseline, "status", "status");
            await AssertFiltersAndFallbackAsync(fixture, route, baseline);
        }

        var filteredTribes = await ItemsAsync(fixture, "/api/agile/tribes",
            $"businessProcessId={processId}&sortBy=name&sortDir=desc");
        Assert.Equal(new[] { "Zulu", "Alfa" }, filteredTribes.Select(row => Text(row, "name")));

        const string rolesRoute = "/api/agile/roles";
        var roles = await ItemsAsync(fixture, rolesRoute, "pageSize=100");
        Assert.Equal(4, roles.Length);
        Assert.Equal(new[] { 0, 4, 4, 10 }, roles.Select(row => row.GetProperty("structureConfigurationCount").GetInt32()).Order());
        // El Rol inactivo conserva sus asignaciones, pero no aporta miembros efectivos.
        Assert.Equal(0, roles.Single(row => Text(row, "code") == "ORDEN-ROL-1").GetProperty("assignedPeople").GetInt32());
        Assert.Equal(new[] { 0, 0, 2, 10 }, roles.Select(row => row.GetProperty("assignedPeople").GetInt32()).Order());
        await AssertSortAsync(fixture, rolesRoute, roles, "name", "name");
        await AssertSortAsync(fixture, rolesRoute, roles, "code", "code");
        await AssertSortAsync(fixture, rolesRoute, roles, "structureConfigurationCount", "structureConfigurationCount", numeric: true);
        await AssertSortAsync(fixture, rolesRoute, roles, "assignedPeople", "assignedPeople", numeric: true);
        await AssertSortAsync(fixture, rolesRoute, roles, "status", "status");
        await AssertFiltersAndFallbackAsync(fixture, rolesRoute, roles);

        const string configurationsRoute = "/api/agile/structureroleconfigurations";
        var configurations = await ItemsAsync(fixture, configurationsRoute, "pageSize=100");
        Assert.Equal(18, configurations.Length);
        await AssertSortAsync(fixture, configurationsRoute, configurations, "agileRole", "agileRoleName");
        await AssertSortAsync(fixture, configurationsRoute, configurations, "structure", "structureName");
        await AssertSortAsync(fixture, configurationsRoute, configurations, "structureType", "structureType");
        await AssertSortAsync(fixture, configurationsRoute, configurations, "assignedPeople", "assignedPeople", numeric: true);
        await AssertSortAsync(fixture, configurationsRoute, configurations, "status", "status");
        var filtered = await ItemsAsync(fixture, configurationsRoute, "search=ORDEN-ROL-1&status=Inactivo&sortBy=structure&sortDir=desc");
        Assert.Equal(4, filtered.Length);
        Assert.All(filtered, row => Assert.Equal("Inactivo", Text(row, "status")));
        Assert.Equal(filtered.Select(row => Text(row, "structureName")).OrderDescending(), filtered.Select(row => Text(row, "structureName")));
    }

    private static async Task AssertSortAsync(PartialUpdateSqlFixture fixture, string route,
        JsonElement[] baseline, string sortBy, string property, bool numeric = false, bool emptyLast = false)
    {
        foreach (var direction in new[] { "asc", "desc" })
        {
            var query = $"sortBy={sortBy}&sortDir={direction}";
            var ordered = await ItemsAsync(fixture, route, query + "&pageSize=100");
            Assert.Equal(baseline.Select(Id).Order(), ordered.Select(Id).Order());
            if (numeric)
            {
                var values = baseline.Select(row => row.GetProperty(property).GetInt32());
                var expected = direction == "asc" ? values.Order() : values.OrderDescending();
                Assert.Equal(expected, ordered.Select(row => row.GetProperty(property).GetInt32()));
            }
            else
            {
                var values = baseline.Select(row => Text(row, property));
                var present = values.Where(value => !emptyLast || !string.IsNullOrWhiteSpace(value));
                var expected = direction == "asc" ? present.Order(StringComparer.OrdinalIgnoreCase) : present.OrderDescending(StringComparer.OrdinalIgnoreCase);
                Assert.Equal(expected.Concat(values.Where(value => emptyLast && string.IsNullOrWhiteSpace(value))),
                    ordered.Select(row => Text(row, property)));
            }

            var paged = new List<Guid>();
            for (var page = 1; page <= (baseline.Length + 1) / 2; page++)
            {
                using var response = await fixture.Client.GetAsync($"{route}?{query}&page={page}&pageSize=2");
                var body = await response.Content.ReadAsStringAsync();
                Assert.True(response.IsSuccessStatusCode, body);
                using var json = JsonDocument.Parse(body);
                Assert.Equal(baseline.Length, json.RootElement.GetProperty("total").GetInt32());
                paged.AddRange(json.RootElement.GetProperty("items").EnumerateArray().Select(Id));
            }
            Assert.Equal(ordered.Select(Id), paged);
            Assert.Equal(baseline.Length, paged.Distinct().Count());
        }
    }

    private static async Task AssertFiltersAndFallbackAsync(PartialUpdateSqlFixture fixture, string route, JsonElement[] baseline)
    {
        var inactive = await ItemsAsync(fixture, route, "search=ORDEN&status=Inactivo&sortBy=name&sortDir=desc");
        Assert.Equal(Id(baseline.Single(row => Text(row, "status") == "Inactivo")), Id(Assert.Single(inactive)));
        Assert.Empty(await ItemsAsync(fixture, route, "search=NoExiste&sortBy=name&sortDir=desc"));
        var fallback = await ItemsAsync(fixture, route, "sortBy=" + Uri.EscapeDataString("name; THROW 51000, 'No ejecutar', 1") + "&sortDir=desc");
        Assert.Equal(baseline.Select(Id), fallback.Select(Id));
        var ascending = await ItemsAsync(fixture, route, "sortBy=name&sortDir=asc");
        var invalidDirection = await ItemsAsync(fixture, route, "sortBy=name&sortDir=" + Uri.EscapeDataString("desc; THROW 51000, 'No ejecutar', 1"));
        Assert.Equal(ascending.Select(Id), invalidDirection.Select(Id));
    }

    private static async Task<JsonElement[]> ItemsAsync(PartialUpdateSqlFixture fixture, string route, string query)
    {
        using var response = await fixture.Client.GetAsync($"{route}?{query}");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);
        using var json = JsonDocument.Parse(body);
        return json.RootElement.GetProperty("items").EnumerateArray().Select(row => row.Clone()).ToArray();
    }

    private static Guid Id(JsonElement row) => row.GetProperty("id").GetGuid();
    private static string Text(JsonElement row, string property) => row.GetProperty(property).GetString() ?? string.Empty;

    private static async Task<Guid> SeedAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        var people = Enumerable.Range(0, 13).Select(index => new Person
        {
            EmployeeNumber = $"ORDEN-P-{index}", FirstName = index == 12 ? "Ana" : "Persona", LastName = index == 12 ? "Actual" : index.ToString()
        }).ToArray();
        var process = new BusinessProcess { Code = "ORDEN-PROC", Name = "Proceso de prueba" };
        db.AddRange(people);
        db.Add(process);
        await db.SaveChangesAsync();

        string[] names = ["Zulu", "Alfa", "Medio", "Alfa"];
        string?[] owners = [null, "Zoe", "Respaldo no visible", "Bea"];
        string[] statuses = ["Activo", "Inactivo", "Activo", "Activo"];
        var tribes = Enumerable.Range(0, 4).Select(i => new AgileTribe
        { Code = $"ORDEN-TR-{i}", Name = names[i], Status = statuses[i], TribeOwnerDisplayName = owners[i], TribeOwnerPersonId = i == 2 ? people[12].Id : null }).ToArray();
        var chapters = Enumerable.Range(0, 4).Select(i => new AgileChapter
        { Code = $"ORDEN-CH-{i}", Name = names[i], Status = statuses[i], ChapterLeadDisplayName = owners[i], ChapterLeadPersonId = i == 2 ? people[12].Id : null }).ToArray();
        var guilds = Enumerable.Range(0, 4).Select(i => new AgileGuild
        { Code = $"ORDEN-GU-{i}", Name = names[i], Status = statuses[i], CommunityLeadDisplayName = owners[i], CommunityLeadPersonId = i == 2 ? people[12].Id : null }).ToArray();
        var roles = Enumerable.Range(0, 4).Select(i => new AgileRole
        { Code = $"ORDEN-ROL-{i}", Name = names[i], Status = statuses[i] }).ToArray();
        db.AddRange(tribes); db.AddRange(chapters); db.AddRange(guilds); db.AddRange(roles);
        await db.SaveChangesAsync();
        var squads = Enumerable.Range(0, 4).Select(i => new AgileSquad
        { Code = $"ORDEN-SQ-{i}", Name = names[i], Status = statuses[i], TribeId = tribes[(i + 1) % 4].Id,
            ProductOwnerDisplayName = owners[i], ProductOwnerPersonId = i == 2 ? people[12].Id : null,
            TechnicalLeadDisplayName = i == 0 ? "Respaldo técnico no visible" : i == 1 ? null : " Zoe ",
            TechnicalLeadPersonId = i == 0 ? people[12].Id : null,
            FunctionalOwnerDisplayName = i == 0 ? " Bea " : i == 1 ? null : i == 2 ? "Bea" : "Respaldo funcional no visible",
            FunctionalOwnerPersonId = i == 3 ? people[12].Id : null }).ToArray();
        db.AddRange(squads);
        db.AddRange(new AgileTribeBusinessProcess { AgileTribeId = tribes[0].Id, BusinessProcessId = process.Id },
            new AgileTribeBusinessProcess { AgileTribeId = tribes[1].Id, BusinessProcessId = process.Id });
        await db.SaveChangesAsync();

        var targets = new Dictionary<string, long[]>
        {
            ["Tribe"] = tribes.Select(row => row.Id).ToArray(), ["Squad"] = squads.Select(row => row.Id).ToArray(),
            ["Chapter"] = chapters.Select(row => row.Id).ToArray(), ["Guild"] = guilds.Select(row => row.Id).ToArray()
        };
        int[] counts = [0, 2, 10, 2];
        foreach (var (kind, ids) in targets)
        {
            for (var i = 1; i < 4; i++)
            {
                db.Add(Configuration(kind, ids[i], roles[i].Id, statuses[i]));
                // La población de Tribe proviene de sus Squads; evita funciones simultáneas en padre e hijo.
                if (kind == "Tribe") continue;
                foreach (var person in people.Take(counts[i]))
                {
                    db.Add(new PersonAgileRoleAssignment
                    {
                        PersonId = person.Id, AgileRoleId = roles[i].Id, StructureType = kind,
                        TribeId = kind == "Tribe" ? ids[i] : null, SquadId = kind == "Squad" ? ids[i] : null,
                        ChapterId = kind == "Chapter" ? ids[i] : null, GuildId = kind == "Guild" ? ids[i] : null
                    });
                }
            }
        }
        foreach (var (kind, ids) in targets.Take(3))
        {
            db.Add(Configuration(kind, ids[0], roles[2].Id, "Activo"));
            db.Add(Configuration(kind, ids[1], roles[2].Id, "Activo"));
        }
        var deletedConfiguration = Configuration("Tribe", tribes[0].Id, roles[0].Id, "Activo");
        deletedConfiguration.IsDeleted = true;
        db.Add(deletedConfiguration);
        db.Add(new PersonAgileRoleAssignment { PersonId = people[11].Id, AgileRoleId = roles[0].Id, StructureType = "Tribe", TribeId = tribes[0].Id, Status = "Removido" });
        db.Add(new PersonAgileRoleAssignment { PersonId = people[10].Id, AgileRoleId = roles[0].Id, StructureType = "Tribe", TribeId = tribes[0].Id, IsDeleted = true });
        db.Add(new AgileTribe { Code = "ORDEN-TR-ELIMINADA", Name = "A eliminada", IsDeleted = true });
        db.Add(new AgileRole { Code = "ORDEN-ROL-ELIMINADO", Name = "A eliminado", IsDeleted = true });
        await db.SaveChangesAsync();
        return process.PublicId;
    }

    private static AgileStructureRoleConfiguration Configuration(string kind, long structureId, long roleId, string status) => new()
    {
        StructureType = kind, AgileRoleId = roleId, Status = status,
        TribeId = kind == "Tribe" ? structureId : null, SquadId = kind == "Squad" ? structureId : null,
        ChapterId = kind == "Chapter" ? structureId : null, GuildId = kind == "Guild" ? structureId : null
    };
}
