using System.Reflection;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class DeviationListNativeSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task SqlJoinsLabelsFiltersPagesAndIndicatorsMatchCanonicalDeviationsWithoutReadingDescriptions()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        var platform = new TechnicalPlatform { Code = "DEV-NATIVE", Name = "Plataforma del desvío" };
        var application = new BusinessApplication { Code = "DEV-NATIVE", Name = "Aplicación del desvío" };
        db.AddRange(platform, application); await db.SaveChangesAsync();
        var technicalConnection = new TechnicalConnection { Code = "DEV-NATIVE", Name = "Conexión del desvío", TechnicalPlatformId = platform.Id };
        db.Add(technicalConnection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "DEV-NATIVE", Name = "Conector del desvío", TechnicalConnectionId = technicalConnection.Id };
        var resource = new TechnicalAccessResource { Code = "DEV-NATIVE", BusinessApplicationId = application.Id, TechnicalConnectionId = technicalConnection.Id };
        db.AddRange(connector, resource); await db.SaveChangesAsync();
        var person = new Person { EmployeeNumber = "DEV-NATIVE", FirstName = "  Ána ", LastName = " Pérez  ", IsDeleted = true };
        var role = new TechnicalRole { Code = "DEV-ROLE", Name = "Rol histórico", IsDeleted = true };
        var permission = new TechnicalPermission { Code = "DEV-PERM", Name = "Permiso histórico",
            BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = resource.Id };
        db.AddRange(person, role, permission); await db.SaveChangesAsync();
        string[] kinds = ["ExcessAccess", "excessaccess", " MissingAccess ", "OrphanAccount", "Unknown"];
        string[] states = ["Open", "open", " Pending ", "Active", "", "InReview", "Closed"];
        string[] levels = ["Critical", "High", "high", "High ", "Medium", "Low", ""];
        var at = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);
        var rows = Enumerable.Range(0, 37).Select(index => new AccessDeviation {
            DeviationNumber = index == 0 ? "   " : $"DEV-{index:D3}", DeviationType = kinds[index % kinds.Length],
            Status = states[index % states.Length], Severity = levels[index % levels.Length],
            SourceDetectedAt = at.AddDays(index % 3).AddSeconds(index), PersonId = index % 2 == 0 ? person.Id : null,
            TechnicalRoleId = index % 3 == 0 ? role.Id : null, TechnicalPermissionId = permission.Id,
            Description = index == 0 ? new string('x', 6_100_000) : "Descripción auxiliar " + index }).ToArray();
        db.AddRange(rows); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service = new ReportService(db); var presenter = new ReportValuePresenter();
        const string code = "LIST_ACCESS_DEVIATIONS";
        const string selected = "deteccion,tipo,persona,cuenta,plataforma_tecnica,aplicacion,acceso,criticidad,detectado,estado";
        var keys = selected.Split(',');
        var builder = typeof(ReportService).GetMethod("BuildAccessDeviationsListRowsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var kpiBuilder = typeof(ReportService).GetMethod("BuildReportKpis", BindingFlags.Static | BindingFlags.NonPublic)!;
        await db.Database.OpenConnectionAsync();
        var connection = (SqlConnection)db.Database.GetDbConnection(); connection.StatisticsEnabled = true;
        foreach (var sort in new[] { "detectado", "persona", "tipo", "criticidad", "estado" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var filters = new Dictionary<string, string> { ["selectedColumns"] = selected, ["sortBy"] = sort, ["sortDir"] = direction };
            connection.ResetStatistics();
            var first = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filters), PageSize: 20));
            var last = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filters), Page: 2, PageSize: 20));
            Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 1_000_000,
                "La página y sus indicadores no deben transferir una Descripción que no presentan ni filtran.");
            var expected = await (Task<List<Dictionary<string, string>>>)builder.Invoke(service,
                [filters, int.MaxValue, CancellationToken.None, null])!;
            var kpis = (IReadOnlyDictionary<string, string>)kpiBuilder.Invoke(null, [code, expected])!;
            Assert.Equal(37, first.Total); Assert.Equal(37, last.Total);
            Assert.Equal(kpis.OrderBy(pair => pair.Key), first.Kpis.OrderBy(pair => pair.Key));
            Assert.Equal(expected.SelectMany(row => keys.Select(key => presenter.PresentRow(code, row, keys, TimeZoneInfo.Utc)[key])),
                first.Items.Concat(last.Items).SelectMany(row => keys.Select(key => row[key])));
        }
        var columnFilter = new Dictionary<string, string> { ["selectedColumns"] = selected, ["column_tipo"] = "Acceso faltante",
            ["sortBy"] = "detectado", ["sortDir"] = "asc" };
        var filtered = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(columnFilter), PageSize: 100));
        Assert.Equal(rows.Count(row => row.DeviationType.Trim() == "MissingAccess"), filtered.Total);
        Assert.All(filtered.Items, row => Assert.Equal("Acceso faltante", row["tipo"]));
        var rawFilter = new Dictionary<string, string> { ["selectedColumns"] = selected, ["status"] = "InReview", ["criticality"] = "High" };
        var byState = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(rawFilter), PageSize: 100));
        // La igualdad SQL conserva la semántica de los filtros escalares anteriores;
        // puede equiparar mayúsculas y espacios finales según la collation de la BD.
        var total = await db.AccessDeviations.CountAsync(row => row.Status == "InReview" && row.Severity == "High");
        Assert.Equal(total, byState.Total);

        var fallbackAccount = new Account { Username = "cuenta-del-hallazgo", PersonId = person.Id, TechnicalPlatformId = platform.Id };
        db.Add(fallbackAccount); await db.SaveChangesAsync();
        string[] findingKinds = ["SoDConflict", "UnauthorizedAccess", "MissingRole", "TerminatedUserAccess", "OrphanAccount",
            "MatrixMismatch", AccessDeviationTypes.UnknownExternalAccess, "RemediationPending"];
        db.AddRange(findingKinds.Select((kind, index) => new AccessDeviation
        {
            DeviationNumber = $"RISK-TYPE-{index:D2}", DeviationType = kind, Status = "Open", Severity = "High",
            AccountId = fallbackAccount.Id, BusinessApplicationId = application.Id,
            TechnicalRoleId = index % 2 == 0 ? role.Id : null, TechnicalPermissionId = permission.Id,
            RecommendedAction = index % 2 == 0 ? "   " : "  Revisar el acceso  "
        }));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        const string riskCode = "CERT_DEVIATIONS";
        const string riskColumns = "deteccion,detectado,evidencia_fecha,origen,resultado_comparacion,desvio,codigo,persona,legajo,cuenta,plataforma_tecnica,aplicacion,rol,permiso,rol_permiso,tipo_objetivo,tipo,hallazgo,estado,severidad,recomendacion,vencimiento,modificado,creado,evidencia";
        var riskKeys = riskColumns.Split(',');
        var riskBuilder = typeof(ReportService).GetMethod("BuildDeviationRowsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (var sort in new[] { "detectado", "persona", "tipo", "estado" })
        foreach (var direction in new[] { "asc", "desc" })
        {
            var filters = new Dictionary<string, string> { ["selectedColumns"] = riskColumns, ["sortBy"] = sort, ["sortDir"] = direction };
            connection.ResetStatistics();
            var page = await service.QueryAsync(new(riskCode, FiltersJson: JsonSerializer.Serialize(filters), PageSize: 100));
            Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 1_000_000,
                "La detección no debe transferir la Descripción ancha si ninguna columna o filtro la necesita.");
            var expected = await (Task<List<Dictionary<string, string>>>)riskBuilder.Invoke(service,
                [filters, null, null, int.MaxValue, CancellationToken.None, null])!;
            Assert.Equal(expected.Count, page.Total);
            Assert.Equal(expected.SelectMany(row => riskKeys.Select(key => presenter.PresentRow(riskCode, row, riskKeys, TimeZoneInfo.Utc)[key])),
                page.Items.SelectMany(row => riskKeys.Select(key => row[key])));
            var expectedKpis = (IReadOnlyDictionary<string, string>)kpiBuilder.Invoke(null, [riskCode, expected])!;
            Assert.Equal(expectedKpis.OrderBy(pair => pair.Key), page.Kpis.OrderBy(pair => pair.Key));
        }

        var configuredZone = await db.SystemParameters.SingleAsync(value => value.Key == SystemTimeZoneParameter.Key);
        configuredZone.Value = "Argentina Standard Time";
        db.Add(new AccessDeviation { DeviationNumber = "DATE-EDGE", DeviationType = "MissingAccess", Status = "Open",
            SourceDetectedAt = new DateTimeOffset(2026, 11, 2, 1, 30, 0, TimeSpan.Zero) });
        await db.SaveChangesAsync();
        var localDateFilter = new Dictionary<string, string>
            { ["selectedColumns"] = selected, ["field_detectado"] = "2026-11-01", ["sortBy"] = "detectado" };
        var localDate = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(localDateFilter), PageSize: 100));
        var expectedDate = await (Task<List<Dictionary<string, string>>>)builder.Invoke(service,
            [localDateFilter, int.MaxValue, CancellationToken.None, null])!;
        expectedDate = (List<Dictionary<string, string>>)typeof(ReportService)
            .GetMethod("ApplyReportFilters", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [expectedDate, localDateFilter, code])!;
        Assert.Equal(expectedDate.Count, localDate.Total);
        Assert.Contains(localDate.Items, row => row["deteccion"] == "DATE-EDGE");
        var exportZone = TimeZoneInfo.FindSystemTimeZoneById(configuredZone.Value);

        // Superar las 512 claves de una ventana: comprobar archivo entero,
        // orden, filtro por etiqueta y conjunto vacío con la misma selección.
        db.AddRange(Enumerable.Range(0, 600).Select(index => new AccessDeviation
        {
            DeviationNumber = $"EXPORT-{index:D4}", DeviationType = kinds[index % kinds.Length],
            Status = states[index % states.Length], Severity = levels[index % levels.Length],
            SourceDetectedAt = at.AddMinutes(index), PersonId = index % 2 == 0 ? person.Id : null,
            TechnicalRoleId = index % 3 == 0 ? role.Id : null, TechnicalPermissionId = permission.Id
        }));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var root = Path.Combine(Path.GetTempPath(), "sataxis-deviation-export", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            var exporter = new ReportService(db, artifactStore: store);
            foreach (var typeFilter in new string?[] { null, "Acceso faltante", "TIPO INEXISTENTE" })
            {
                var filters = new Dictionary<string, string>
                {
                    ["selectedColumns"] = selected, ["sortBy"] = "persona", ["sortDir"] = "desc"
                };
                if (typeFilter is not null) filters["column_tipo"] = typeFilter;
                var expected = await (Task<List<Dictionary<string, string>>>)builder.Invoke(service,
                    [filters, int.MaxValue, CancellationToken.None, null])!;
                if (typeFilter is not null) expected = expected.Where(row => row["tipo"] == typeFilter).ToList();
                var generated = await exporter.GenerateAsync(new(code, "CSV", FiltersJson: JsonSerializer.Serialize(filters)));
                var run = await db.ReportRuns.AsNoTracking().SingleAsync(row => row.PublicId == generated.Id);
                Assert.True(generated.Status == "Completed", run.Error);
                await using var file = await store.OpenReadAsync(run.Content);
                using var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(file!, System.Text.Encoding.UTF8)
                    { HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
                parser.SetDelimiters(";"); Assert.NotNull(parser.ReadFields());
                var actual = new List<string[]>();
                while (!parser.EndOfData) actual.Add(parser.ReadFields()!);
                Assert.Equal(expected.Count, actual.Count);
                Assert.Equal(expected.SelectMany(row => keys.Select(key => presenter.PresentRow(code, row, keys, exportZone)[key])),
                    actual.SelectMany(row => row));
            }
            var riskFilters = new Dictionary<string, string>
                { ["selectedColumns"] = riskColumns, ["sortBy"] = "persona", ["sortDir"] = "desc" };
            var riskExpected = await (Task<List<Dictionary<string, string>>>)riskBuilder.Invoke(service,
                [riskFilters, null, null, int.MaxValue, CancellationToken.None, null])!;
            var riskGenerated = await exporter.GenerateAsync(new(riskCode, "CSV", FiltersJson: JsonSerializer.Serialize(riskFilters)));
            var riskRun = await db.ReportRuns.AsNoTracking().SingleAsync(row => row.PublicId == riskGenerated.Id);
            Assert.True(riskGenerated.Status == "Completed", riskRun.Error);
            await using var riskFile = await store.OpenReadAsync(riskRun.Content);
            using var riskParser = new Microsoft.VisualBasic.FileIO.TextFieldParser(riskFile!, System.Text.Encoding.UTF8)
                { HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
            riskParser.SetDelimiters(";"); Assert.NotNull(riskParser.ReadFields());
            var riskActual = new List<string[]>();
            while (!riskParser.EndOfData) riskActual.Add(riskParser.ReadFields()!);
            Assert.Equal(riskExpected.Count, riskActual.Count);
            Assert.Equal(riskExpected.SelectMany(row => riskKeys.Select(key => presenter.PresentRow(riskCode, row, riskKeys, exportZone)[key])),
                riskActual.SelectMany(row => row));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
