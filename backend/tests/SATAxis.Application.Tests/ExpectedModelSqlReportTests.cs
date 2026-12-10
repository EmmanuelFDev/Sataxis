using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ExpectedModelSqlReportTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task SqlPageFiltersIndicatorsAndCompleteFilesKeepTheExpectedModelSemantics()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (labor, platform) = await SeedAsync(db);
        var root = Path.Combine(Path.GetTempPath(), "sataxis-model-report", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            var service = new ReportService(db, artifactStore: store);
            const string columns = "puesto,tipo,acceso_esperado,mecanismo_asignacion,objeto_tecnico,comando_consulta,modo_aplicacion,criticidad";
            string Filters(params (string Key, string Value)[] values) => System.Text.Json.JsonSerializer.Serialize(
                values.Append((Key: "selectedColumns", Value: columns)).ToDictionary(pair => pair.Key, pair => pair.Value));
            var all = await service.QueryAsync(new("EXPECTED_MODEL", FiltersJson: Filters(), PageSize: 200));
            Assert.Equal(2, all.Total);
            Assert.Equal("2", all.Kpis["Reglas esperadas"]);
            Assert.Equal("2", all.Kpis["Criticidad alta"]);
            Assert.Equal(new[] { "Rol", "Permiso" }, all.Items.Select(row => row["tipo"]));
            Assert.All(all.Items, row => Assert.Equal("Rol o permiso SQL", row["mecanismo_asignacion"]));
            var permission = all.Items.Single(row => row["tipo"] == "Permiso");
            Assert.Equal("dbo.ventas", permission["objeto_tecnico"]);
            Assert.Equal("SELECT 1", permission["comando_consulta"]);
            Assert.Equal("Automático controlado", permission["modo_aplicacion"]);
            var page = await service.QueryAsync(new("EXPECTED_MODEL", FiltersJson: Filters(), Page: 99999, PageSize: 1, SortBy: "tipo", SortDir: "asc"));
            Assert.Equal(2, page.Page);
            Assert.Equal("Rol", Assert.Single(page.Items)["tipo"]);
            Assert.Equal(all.Kpis.OrderBy(pair => pair.Key), page.Kpis.OrderBy(pair => pair.Key));
            Assert.Equal(2, (await service.QueryAsync(new("EXPECTED_MODEL", FiltersJson: Filters(("labor_role_public_id", labor.PublicId.ToString()),
                ("technical_platform_public_id", platform.PublicId.ToString()))))).Total);
            Assert.Equal(1, (await service.QueryAsync(new("EXPECTED_MODEL", FiltersJson: Filters(("field_tipo", "Permiso"))))).Total);
            Assert.Equal(0, (await service.QueryAsync(new("EXPECTED_MODEL", FiltersJson: Filters(("column_puesto", "Ambito"))))).Total);
            Assert.Equal(2, (await service.QueryAsync(new("EXPECTED_MODEL", FiltersJson: Filters(("column_puesto", "ÁMBITO"))))).Total);
            Assert.Equal(0, (await service.QueryAsync(new("EXPECTED_MODEL", DateFrom: DateTimeOffset.UtcNow.AddDays(1)))).Total);
            foreach (var format in new[] { "CSV", "EXCEL" })
            {
                var generated = await service.GenerateAsync(new("EXPECTED_MODEL", format, FiltersJson: Filters()));
                var run = await db.ReportRuns.AsNoTracking().SingleAsync(row => row.PublicId == generated.Id);
                Assert.True(generated.Status == "Completed", run.Error);
                Assert.StartsWith("artifact:", run.Content);
                await using var file = await store.OpenReadAsync(run.Content);
                Assert.NotNull(file);
                Assert.True(file.Length > 0);
                if (format == "CSV")
                {
                    using var input = new StreamReader(file);
                    var content = await input.ReadToEndAsync();
                    Assert.Equal(3, content.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
                    Assert.Contains("\"SELECT 1\"", content);
                    Assert.Contains("\"Ámbito\"", content);
                }
                else
                {
                    var preview = await new ReportWorkbookPreviewService(store).ReadAsync(run, 1, 1, 100);
                    Assert.Equal(3, preview.Total);
                    Assert.Contains(preview.Rows, row => row.Contains("SELECT 1"));
                }
            }
            // Un comando no seleccionado puede ser grande. No debe entrar en la
            // preparación del archivo ni impedir exportar las columnas pequeñas.
            await db.Database.ExecuteSqlRawAsync("UPDATE sataxis.TechnicalPermissionOperation SET CommandTemplate=REPLICATE(CONVERT(nvarchar(max),N'q'),2500000)");
            var compact = await service.GenerateAsync(new("EXPECTED_MODEL", "EXCEL", FiltersJson: "{\"selectedColumns\":\"puesto,tipo\"}"));
            var compactRun = await db.ReportRuns.AsNoTracking().SingleAsync(row => row.PublicId == compact.Id);
            Assert.True(compact.Status == "Completed", compactRun.Error);
            var compactPreview = await new ReportWorkbookPreviewService(store).ReadAsync(compactRun, 1, 1, 100);
            Assert.Equal(3, compactPreview.Total);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static async Task<(LaborRole Labor, TechnicalPlatform Platform)> SeedAsync(SataxisDbContext db)
    {
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        var platform = new TechnicalPlatform { Code = "SQL-REPORT", Name = "SQL de reporte" };
        var app = new BusinessApplication { Code = "APP-REPORT", Name = "Ventas" };
        var labor = new LaborRole { Code = "LAB-REPORT", Name = "Ámbito" };
        db.AddRange(platform, app, labor); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CON-REPORT", Name = "Conexión de reporte", Type = "SqlServer", TechnicalPlatformId = platform.Id };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "CTR-REPORT", Name = "Conector de reporte", TechnicalConnectionId = connection.Id };
        var resource = new TechnicalAccessResource { Code = "RES-REPORT", ExternalReference = " dbo.ventas ", TechnicalConnectionId = connection.Id };
        db.AddRange(connector, resource); await db.SaveChangesAsync();
        var role = new TechnicalRole { Code = "ROL-REPORT", Name = "Consultar ventas", Criticality = "High", MaterializationMode = "PlatformEntitlement", ConnectorId = connector.Id, BusinessApplicationId = app.Id };
        var permission = new TechnicalPermission { Code = "PER-REPORT", Name = "Leer ventas", Criticality = "Critical", ConnectorId = connector.Id,
            TechnicalAccessResourceId = resource.Id, BusinessApplicationId = app.Id, Action = "Read" };
        db.AddRange(role, permission); await db.SaveChangesAsync();
        var instant = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);
        db.AddRange(new LaborRoleTechnicalRoleRequirement { LaborRoleId = labor.Id, TechnicalRoleId = role.Id, CreatedAt = instant },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = labor.Id, TechnicalPermissionId = permission.Id, CreatedAt = instant },
            new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = "Query", ExecutionMode = "Automatic", CommandTemplate = " \tSELECT 1\r\n" });
        await db.SaveChangesAsync();
        return (labor, platform);
    }
}
