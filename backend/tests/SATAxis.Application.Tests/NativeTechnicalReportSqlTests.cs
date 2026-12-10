using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.VisualBasic.FileIO;
using SATAxis.Application.Operations;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class NativeTechnicalReportSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task NativeReportsAndCatalogKeepInheritedDestinationsAndCombinedFilters()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        Assert.False(new SqlConnectionStringBuilder(db.Database.GetConnectionString()).MultipleActiveResultSets);
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "America/Argentina/Buenos_Aires" });
        var platform = new TechnicalPlatform { Code = "NATIVE", Name = "Plataforma nativa" };
        var application = new BusinessApplication { Code = "NATIVE", Name = "Aplicación nativa" };
        var other = new BusinessApplication { Code = "OTHER", Name = "Otra aplicación" };
        db.AddRange(platform, application, other); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "NATIVE", Name = "Conexión nativa", TechnicalPlatformId = platform.Id,
            ConfigurationJson = "{\"marker\":\"__CONFIGURACION_NO_LISTAR__\"}" };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "NATIVE", Name = "Conector nativo", TechnicalConnectionId = connection.Id,
            OperationalConfigurationJson = "{\"mode\":\"QA\",\"query\":\"__COMANDO_NO_LISTAR__\"}" };
        var resource = new TechnicalAccessResource { Code = "NATIVE", BusinessApplicationId = application.Id, TechnicalConnectionId = connection.Id };
        db.AddRange(connector, resource); await db.SaveChangesAsync();
        db.Add(new BusinessApplicationConnector { BusinessApplicationId = application.Id, ConnectorId = connector.Id });
        var permission = new TechnicalPermission { Code = "NATIVE", Name = "Permiso heredado", Action = "Read",
            BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id };
        var physical = new TechnicalRole { Code = "PHYSICAL", Name = "Rol físico", MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
            BusinessApplicationId = application.Id, ConnectorId = connector.Id };
        var root = new TechnicalRole { Code = "ROOT", Name = "Contenedor raíz", MaterializationMode = TechnicalRoleMaterializationModes.LogicalContainer };
        var child = new TechnicalRole { Code = "CHILD", Name = "Contenedor intermedio", MaterializationMode = TechnicalRoleMaterializationModes.LogicalContainer };
        var unrelated = new TechnicalRole { Code = "UNRELATED", Name = "Contenedor sin destino", MaterializationMode = TechnicalRoleMaterializationModes.LogicalContainer };
        db.AddRange(permission, physical, root, child, unrelated); await db.SaveChangesAsync();
        db.AddRange(new TechnicalRolePermission { TechnicalRoleId = child.Id, TechnicalPermissionId = permission.Id },
            new TechnicalRoleComposition { ReceivingTechnicalRoleId = root.Id, ContributingTechnicalRoleId = child.Id });
        await db.SaveChangesAsync();
        var tables = new TechnicalCatalogTableQueryService(db);
        var connectorPage = await tables.ListAsync(false, new(PageSize: 100, Search: "nativo", SortBy: "name"));
        Assert.Equal(1, connectorPage.Total);
        Assert.Equal("QA", Assert.Single(connectorPage.Items).Environment);
        Assert.Equal(platform.PublicId, connectorPage.Items[0].TechnicalPlatformId);
        Assert.DoesNotContain("__COMANDO_NO_LISTAR__", JsonSerializer.Serialize(connectorPage));
        var connectionPage = await tables.ListAsync(true, new(PageSize: 100));
        Assert.Equal(1, Assert.Single(connectionPage.Items).ConnectorCount);
        Assert.DoesNotContain("__CONFIGURACION_NO_LISTAR__", JsonSerializer.Serialize(connectionPage));
        Assert.Empty((await tables.ListAsync(false, new(Filters: new Dictionary<string, string>
            { ["technicalPlatformId"] = Guid.NewGuid().ToString() }))).Items);
        var filters = new Dictionary<string, string>
        { ["businessApplicationId"] = application.PublicId.ToString(), ["connectorId"] = connector.PublicId.ToString(), ["selectedColumns"] = "nombre,codigo" };
        var reports = new ReportService(db, currentSysUser: await ReportSourceTestActor.CreateAsync(db,
            "LIST_APPLICATIONS", "LIST_TECHNICAL_CONNECTIONS", "LIST_CONNECTORS"));
        var roles = await reports.QueryAsync(new("LIST_TECHNICAL_ROLES", FiltersJson: JsonSerializer.Serialize(filters), PageSize: 100));
        Assert.Equal(3, roles.Total);
        Assert.Equal(new[] { "CHILD", "ROOT", "PHYSICAL" }, roles.Items.Select(row => row["codigo"]));
        var catalog = await new TechnicalAccessCatalogService(db).SearchTechnicalRolesAsync(null, application.PublicId, connector.PublicId, 1, 100);
        Assert.Equal(roles.Items.Select(row => row["codigo"]), catalog.Items.Select(item => item.Code));
        filters["businessApplicationId"] = other.PublicId.ToString();
        Assert.Equal(0, (await reports.QueryAsync(new("LIST_TECHNICAL_ROLES", FiltersJson: JsonSerializer.Serialize(filters)))).Total);
        filters.Clear(); filters["column_codigo"] = application.Code;
        Assert.Equal(1, (await reports.QueryAsync(new("LIST_APPLICATIONS", FiltersJson: JsonSerializer.Serialize(filters)))).Total);
        filters.Clear(); filters["technicalPlatformId"] = Guid.NewGuid().ToString();
        Assert.Equal(0, (await reports.QueryAsync(new("LIST_TECHNICAL_CONNECTIONS", FiltersJson: JsonSerializer.Serialize(filters)))).Total);
        Assert.Equal(0, (await reports.QueryAsync(new("LIST_CONNECTORS", FiltersJson: JsonSerializer.Serialize(filters)))).Total);

        db.Add(new ExecutionQueueItem { EntityType = nameof(TechnicalRole), EntityId = root.Id,
            JobType = ExecutionQueueTypes.RoleModelApplication, OperationType = ExecutionOperationTypes.UpdateAttributes,
            QueueName = "benchmark-sin-worker", Status = ExecutionQueueStatuses.Queued });
        await db.SaveChangesAsync();
        var exportFilters = JsonSerializer.Serialize(new { businessApplicationId = application.PublicId,
            selectedColumns = "codigo,nombre,tareas_pendientes", sortBy = "governance", sortDir = "asc" });
        var governed = await reports.QueryAsync(new("LIST_TECHNICAL_ROLES", FiltersJson: exportFilters, PageSize: 1));
        Assert.Equal(3, governed.Total);
        Assert.Equal("ROOT", Assert.Single(governed.Items)["codigo"]);
        var directory = Path.Combine(Path.GetTempPath(), "SATAxisNativeReports_" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = directory }).Build());
            var exporter = new ReportService(db, artifactStore: store);
            var exported = await exporter.GenerateAsync(new("LIST_TECHNICAL_ROLES", "CSV", FiltersJson: exportFilters));
            var run = await db.ReportRuns.SingleAsync();
            Assert.True(exported.Status == "Completed", run.Error);
            await using var stream = await exporter.OpenRunContentAsync(run.PublicId);
            using var parser = new TextFieldParser(stream!);
            parser.SetDelimiters(";");
            parser.HasFieldsEnclosedInQuotes = true;
            Assert.NotNull(parser.ReadFields());
            var codes = new List<string>();
            while (!parser.EndOfData) codes.Add(parser.ReadFields()![0]);
            Assert.Equal(new[] { "ROOT", "CHILD", "PHYSICAL" }, codes);
        }
        finally
        {
            var full = Path.GetFullPath(directory);
            var temp = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(temp, StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(full).StartsWith("SATAxisNativeReports_", StringComparison.Ordinal))
                throw new InvalidOperationException("La limpieza sólo admite el directorio temporal de esta prueba.");
            if (Directory.Exists(full)) Directory.Delete(full, recursive: true);
        }
    }
}
