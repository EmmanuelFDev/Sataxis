using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class TechnicalListSqlReportTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task AccessCatalogWindowsKeepContainerDestinationsFiltersAndGlobalOrdering()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var app = new BusinessApplication { Code = "CAT-APP", Name = "Aplicación" };
        var platform = new TechnicalPlatform { Code = "CAT-PL", Name = "Plataforma" };
        db.AddRange(app, platform, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" }); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CAT-CN", Name = "Conexión", TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "CAT-CTR", Name = "Conector", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource { Code = "CAT-RESOURCE", ResourceType = TechnicalAccessResourceTypes.ActiveDirectoryGroup,
            ExternalReference = "GRUPO_SINTETICO", ExternalReferenceType = "SamAccountName", BusinessApplicationId = app.Id, TechnicalConnectionId = connection.Id };
        db.AddRange(connector, resource); await db.SaveChangesAsync();
        db.Add(new BusinessApplicationConnector { BusinessApplicationId = app.Id, ConnectorId = connector.Id }); await db.SaveChangesAsync();
        var roles = Enumerable.Range(0, 105).Select(index => new TechnicalRole { Code = $"ROLE-{index:D3}", Name = $"Rol {104-index:D3}",
            BusinessApplicationId = app.Id, ConnectorId = connector.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            Criticality = index % 3 == 0 ? "None" : index % 3 == 1 ? "High" : "Low", Status = index % 5 == 0 ? "Inactive" : "Active" }).ToArray();
        var permissions = Enumerable.Range(0, 105).Select(index => new TechnicalPermission { Code = $"PERM-{index:D3}", Name = $"Permiso {104-index:D3}",
            BusinessApplicationId = app.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id, Action = "AdGroupMembership",
            Criticality = index % 3 == 0 ? "None" : index % 3 == 1 ? "High" : "Low", Status = index % 5 == 0 ? "Inactive" : "Active" }).ToArray();
        var container = new TechnicalRole { Code = "CONTAINER", Name = "Contenedor relacionado" };
        db.AddRange(roles); db.AddRange(permissions); db.Add(container); await db.SaveChangesAsync();
        db.Add(new TechnicalRoleComposition { ReceivingTechnicalRoleId = container.Id, ContributingTechnicalRoleId = roles[^1].Id });
        db.AddRange(roles.Select((role, index) => new TechnicalRolePermission { TechnicalRoleId = role.Id, TechnicalPermissionId = permissions[index].Id }));
        await db.SaveChangesAsync();
        var root = Path.Combine(Path.GetTempPath(), "sataxis-access-catalog-reports", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            var service = new ReportService(db, artifactStore: store,
                currentSysUser: await ReportSourceTestActor.CreateAsync(db, "LIST_TECHNICAL_CONNECTIONS", "LIST_CONNECTORS"));
            var presenter = new ReportValuePresenter();
            const string columns = "nombre,codigo,plataforma_tecnica,aplicacion,conector,criticidad,tareas_pendientes,estado";
            foreach (var roleReport in new[] { true, false })
            foreach (var sort in new[] { "applicationName", "criticality", "governance" })
            {
                var code = roleReport ? "LIST_TECHNICAL_ROLES" : "LIST_TECHNICAL_PERMISSIONS";
                var filters = new Dictionary<string, string> { ["selectedColumns"] = columns, ["sortBy"] = sort, ["sortDir"] = "desc",
                    ["businessApplicationId"] = app.PublicId.ToString(), ["connectorId"] = connector.PublicId.ToString() };
                var page = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filters), Page: 99999, PageSize: 25));
                var method = typeof(ReportService).GetMethod("BuildTechnicalAccessCatalogListRowsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var expected = await (Task<List<Dictionary<string, string>>>)method.Invoke(service, [roleReport, filters, int.MaxValue, CancellationToken.None, null])!;
                Assert.Equal(roleReport ? 106 : 105, page.Total); Assert.Equal(5, page.Page);
                var keys = columns.Split(','); var tail = expected.Skip(100).Select(row => presenter.PresentRow(code, row, keys, TimeZoneInfo.Utc));
                Assert.Equal(tail.SelectMany(row => keys.Select(key => row[key])), page.Items.SelectMany(row => keys.Select(key => row[key])));
                if (sort == "governance")
                {
                    var generated = await service.GenerateAsync(new(code, "EXCEL", FiltersJson: JsonSerializer.Serialize(filters)));
                    var run = await db.ReportRuns.AsNoTracking().SingleAsync(row => row.PublicId == generated.Id);
                    Assert.True(generated.Status == "Completed", run.Error);
                    Assert.Equal(page.Total + 1, (await new ReportWorkbookPreviewService(store).ReadAsync(run, 0, 1, 100)).Total);
                }
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task WindowsKeepOwnersRelationshipsIndicatorsOrderingAndCompleteFiles()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var owner = new Person { EmployeeNumber = "OWNER", FirstName = "Ana", LastName = "Pérez", Email = "owner@technical.example.test" };
        db.AddRange(owner, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" }); await db.SaveChangesAsync();
        var platforms = Enumerable.Range(0, 105).Select(index => new TechnicalPlatform { Code = $"PL-{index:D3}", Name = $"Ámbito {104-index:D3}",
            TechnicalOwnerPersonId = index % 2 == 0 ? owner.Id : null, Criticality = index % 2 == 0 ? "Low" : "High", Status = index % 5 == 0 ? "Inactive" : "Active" }).ToArray();
        db.AddRange(platforms); await db.SaveChangesAsync();
        var connections = platforms.Select((platform, index) => new TechnicalConnection { Code = $"TC-{index:D3}", Name = platform.Name,
            Type = "SqlServer", TechnicalPlatformId = platform.Id }).ToArray();
        var accounts = platforms.Select((platform, index) => new Account { Username = $"cuenta-{104-index:D3}", PersonId = owner.Id,
            TechnicalPlatformId = platform.Id, IsPrivileged = index % 3 == 0 }).ToArray();
        db.AddRange(connections); db.AddRange(accounts); await db.SaveChangesAsync();
        db.AddRange(connections.Select((connection, index) => new Connector { Code = $"CTR-{index:D3}", Name = connection.Name,
            TechnicalConnectionId = connection.Id, OperationalConfigurationJson = JsonSerializer.Serialize(new { environment = index % 2 == 0 ? "Production" : "Test" }) }));
        await db.SaveChangesAsync();
        var root = Path.Combine(Path.GetTempPath(), "sataxis-technical-reports", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            var service = new ReportService(db, artifactStore: store,
                currentSysUser: await ReportSourceTestActor.CreateAsync(db, "LIST_ACCOUNTS"));
            var presenter = new ReportValuePresenter();
            foreach (var (code, builder, columns, sort) in new[]
            {
                ("LIST_TECHNICAL_PLATFORMS", "BuildTechnicalPlatformsListRowsAsync", "nombre,codigo,tipo,responsable_tecnico,responsable_funcional,responsable_seguridad,criticidad,tareas_pendientes,estado", "criticidad"),
                ("LIST_ACCOUNTS", "BuildAccountsListRowsAsync", "cuenta,legajo,plataforma_tecnica,tipo,dominio,persona,clasificacion,tareas_pendientes,estado", "clasificacion"),
                ("LIST_TECHNICAL_CONNECTIONS", "BuildTechnicalConnectionsListRowsAsync", "nombre,codigo,tipo,plataforma_tecnica,cantidad_conectores,tareas_pendientes,estado", "cantidad_conectores"),
                ("LIST_CONNECTORS", "BuildConnectorsListRowsAsync", "nombre,codigo,tipo,plataforma_tecnica,conexion,ambiente,tareas_pendientes,estado", "ambiente")
            })
            {
                foreach (var direction in new[] { "asc", "desc" })
                {
                    var filters = new Dictionary<string, string> { ["selectedColumns"] = columns, ["sortBy"] = sort, ["sortDir"] = direction };
                    var method = typeof(ReportService).GetMethod(builder, BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var expected = await (Task<List<Dictionary<string, string>>>)method.Invoke(service, [filters, int.MaxValue, CancellationToken.None, null])!;
                    var kpiMethod = typeof(ReportService).GetMethod("BuildReportKpis", BindingFlags.Static | BindingFlags.NonPublic)!;
                    var kpis = (IReadOnlyDictionary<string, string>)kpiMethod.Invoke(null, [code, expected])!;
                    var page = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filters), Page: 99999, PageSize: 25));
                    Assert.Equal(105, page.Total); Assert.Equal(5, page.Page); Assert.Equal(5, page.Items.Count);
                    Assert.Equal(kpis.OrderBy(pair => pair.Key), page.Kpis.OrderBy(pair => pair.Key));
                    var keys = columns.Split(',');
                    var tail = expected.Skip(100).Select(row => presenter.PresentRow(code, row, keys, TimeZoneInfo.Utc));
                    Assert.Equal(tail.SelectMany(row => keys.Select(key => row[key])), page.Items.SelectMany(row => keys.Select(key => row[key])));
                }
                var generated = await service.GenerateAsync(new(code, "EXCEL", FiltersJson: JsonSerializer.Serialize(new { selectedColumns = columns })));
                var run = await db.ReportRuns.AsNoTracking().SingleAsync(row => row.PublicId == generated.Id);
                Assert.True(generated.Status == "Completed", run.Error);
                var last = await new ReportWorkbookPreviewService(store).ReadAsync(run, 0, 2, 100);
                Assert.Equal(106, last.Total); Assert.Equal(6, last.Rows.Count);
            }
            var scoped = await service.QueryAsync(new("LIST_ACCOUNTS", FiltersJson: JsonSerializer.Serialize(new { technicalPlatformId = platforms[0].PublicId })));
            Assert.Equal(1, scoped.Total);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
