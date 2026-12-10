using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationSqlReportTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task WideCoverageIsPagedInSqlAndFiltersCannotCreateFalseMissingCombinations()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var campaign = new CertificationCampaign { Code = "WIDE-CERT", Name = "Cobertura amplia" };
        var people = Enumerable.Range(0, 400).Select(index => new Person { EmployeeNumber = $"WIDE-P{index:D3}", FirstName = $"Persona {index:D3}" }).ToArray();
        var apps = Enumerable.Range(0, 400).Select(index => new BusinessApplication { Code = $"WIDE-A{index:D3}", Name = $"Aplicación {index:D3}" }).ToArray();
        db.AddRange(campaign, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        db.AddRange(people); db.AddRange(apps); await db.SaveChangesAsync();
        var connector = Guid.NewGuid(); var instant = DateTimeOffset.UtcNow;
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "WIDE-RUN", Status = "Completed",
            ScopeSnapshotJson = JsonSerializer.Serialize(new
            {
                PersonContexts = people.Select(person => new CertificationPersonContextSnapshot(person.Id, person.PublicId, null,
                    person.FirstName, person.EmployeeNumber, instant, [], [], [])),
                TechnicalScopeApplications = apps.Select(app => new { BusinessApplicationId = app.Id, ApplicationName = app.Name, ConnectorIds = new[] { connector } })
            }), EvidenceSourcesJson = JsonSerializer.Serialize(new[] { new { ConnectorId = connector, ConnectorName = "Fuente completa", Status = "Completed" } }) };
        db.Add(run); await db.SaveChangesAsync();
        db.Add(new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id, PersonId = people[0].Id,
            BusinessApplicationId = apps[0].Id, SequenceNumber = 1, CanonicalAccessKey = "WIDE-KEY", AccessDisplayName = "Acceso histórico" });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service = new ReportService(db);
        var filters = new Dictionary<string, string> { ["runId"] = run.PublicId.ToString(), ["selectedColumns"] = "persona,legajo,aplicacion,resultado,tipo_fila" };
        var page = await service.QueryAsync(new("CERT_CAMPAIGN_RESULTS", FiltersJson: JsonSerializer.Serialize(filters), PageSize: 25));
        Assert.Equal(160_000, page.Total); Assert.Equal(25, page.Items.Count);
        Assert.Equal("1", page.Kpis["Ítems revisados"]); Assert.Equal("400", page.Kpis["Personas"]);
        filters["persona"] = "WIDE-P000"; filters["resultado"] = "Sin accesos aplicables";
        var narrowed = await service.QueryAsync(new("CERT_CAMPAIGN_RESULTS", FiltersJson: JsonSerializer.Serialize(filters), PageSize: 25));
        Assert.Equal(399, narrowed.Total); Assert.Equal("0", narrowed.Kpis["Ítems revisados"]);
        Assert.DoesNotContain(narrowed.Items, row => row["aplicacion"] == "Aplicación 000");
        var last = await service.QueryAsync(new("CERT_CAMPAIGN_RESULTS", FiltersJson: JsonSerializer.Serialize(filters), Page: 99999, PageSize: 25));
        Assert.Equal(16, last.Page); Assert.Equal(24, last.Items.Count);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task WindowsCoverageIndicatorsAndSixWorkbookSheetsMatchTheCanonicalReport()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var campaign = new CertificationCampaign { Code = "CERT-SQL", Name = "Campaña congelada" };
        var platform = new TechnicalPlatform { Code = "CERT-PL", Name = "Plataforma actual" };
        var apps = Enumerable.Range(0, 2).Select(index => new BusinessApplication { Code = $"CERT-APP-{index}", Name = $"Aplicación actual {index}" }).ToArray();
        var people = Enumerable.Range(0, 2).Select(index => new Person { EmployeeNumber = $"CERT-P-{index}", FirstName = $"Persona actual {index}" }).ToArray();
        db.AddRange(campaign, platform, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        db.AddRange(apps); db.AddRange(people); await db.SaveChangesAsync();
        var connector = Guid.NewGuid(); var failedConnector = Guid.NewGuid(); var instant = DateTimeOffset.UtcNow;
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CERT-RUN", Status = "Completed",
            StartedAt = instant.AddMinutes(-1), FinishedAt = instant,
            ScopeSnapshotJson = JsonSerializer.Serialize(new
            {
                PersonContexts = people.Select((person, index) => new CertificationPersonContextSnapshot(person.Id, person.PublicId, null,
                    $"Persona histórica {index}", $"HIST-{index}", instant, [], [], [])).ToArray(),
                TechnicalScopeApplications = apps.Select((app, index) => new { BusinessApplicationId = app.Id, TechnicalPlatformId = platform.Id,
                    ApplicationName = $"Aplicación histórica {index}", TechnicalPlatformName = "Plataforma histórica",
                    ConnectorIds = new[] { index == 0 ? connector : failedConnector } }).ToArray()
            }),
            EvidenceSourcesJson = JsonSerializer.Serialize(new[]
            {
                new { ConnectorId = connector, ConnectorName = "Fuente válida", Status = "Completed", RunId = Guid.NewGuid(), RecordsRead = 105, ErrorCount = 0 },
                new { ConnectorId = failedConnector, ConnectorName = "Fuente fallida", Status = "Failed", RunId = Guid.NewGuid(), RecordsRead = 0, ErrorCount = 1 }
            }) };
        db.Add(run); await db.SaveChangesAsync();
        var capabilities = JsonSerializer.Serialize(new[] { new CertificationEffectiveCapabilitySnapshot(42, "CAP-42", "Capacidad histórica", "High", []) });
        var items = Enumerable.Range(0, 515).Select(index => new CertificationItem
        {
            CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id, PersonId = people[0].Id,
            BusinessApplicationId = apps[0].Id, TechnicalPlatformId = platform.Id, SequenceNumber = index + 1,
            CanonicalAccessKey = $"CERT-KEY-{index:D3}", EffectiveCapabilitiesSnapshotJson = index % 3 == 0 ? capabilities : "[]"
        }).ToArray();
        db.AddRange(items); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var root = Path.Combine(Path.GetTempPath(), "sataxis-certification-reports", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            var service = new ReportService(db, artifactStore: store); var presenter = new ReportValuePresenter();
            const string code = "CERT_CAMPAIGN_RESULTS";
            const string selected = "persona,legajo,cuenta,plataforma_tecnica,aplicacion,resultado,resultado_codigo,hallazgo,severidad,estado_evidencia,motivo_cobertura,estado_remediacion,inicio_ejecucion,fin_ejecucion,creado,tipo_fila,fuentes_ejecucion,capacidades_efectivas";
            foreach (var sort in new[] { "", "persona", "resultado" })
            {
                var filters = new Dictionary<string, string> { ["runId"] = run.PublicId.ToString(), ["selectedColumns"] = selected };
                if (sort.Length > 0) { filters["sortBy"] = sort; filters["sortDir"] = "desc"; }
                var page = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filters), Page: 1, PageSize: 200));
                var expected = await CanonicalRows(service, filters);
                Assert.Equal(items.Length + 3, expected.Count); Assert.Equal(expected.Count, page.Total);
                Assert.Equal(CanonicalKpis(expected).OrderBy(pair => pair.Key), page.Kpis.OrderBy(pair => pair.Key));
                var keys = selected.Split(',');
                var expectedValues = expected.Take(200).SelectMany(row => keys.Select(key => presenter.PresentRow(code, row, keys, TimeZoneInfo.Utc)[key]));
                Assert.Equal(expectedValues, page.Items.SelectMany(row => keys.Select(key => row[key])));
                var last = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filters), Page: 99999, PageSize: 200));
                var lastPage = (int)Math.Ceiling(expected.Count / 200d);
                Assert.Equal(lastPage, last.Page); Assert.Equal(expected.Count - (lastPage - 1) * 200, last.Items.Count);
                Assert.Equal(expected.Skip((lastPage - 1) * 200).SelectMany(row => keys.Select(key => presenter.PresentRow(code, row, keys, TimeZoneInfo.Utc)[key])),
                    last.Items.SelectMany(row => keys.Select(key => row[key])));
            }
            // Resultados tiene sólo tres columnas. Las otras cinco hojas deben
            // conservar el contexto y todos los detalles del registro original.
            var exportFilters = new Dictionary<string, string> { ["runId"] = run.PublicId.ToString(), ["selectedColumns"] = "persona,aplicacion,resultado", ["customReportName"] = "Certificación SQL" };
            var csvFilters = new Dictionary<string, string>(exportFilters) { ["sortBy"] = "persona", ["sortDir"] = "desc" };
            var csvExpected = await CanonicalRows(service, csvFilters);
            var csvGenerated = await service.GenerateAsync(new(code, "CSV", FiltersJson: JsonSerializer.Serialize(csvFilters)));
            var csvSaved = await db.ReportRuns.AsNoTracking().SingleAsync(row => row.PublicId == csvGenerated.Id);
            Assert.True(csvGenerated.Status == "Completed", csvSaved.Error);
            await using (var csvFile = await store.OpenReadAsync(csvSaved.Content))
            using (var parser = new Microsoft.VisualBasic.FileIO.TextFieldParser(csvFile!, System.Text.Encoding.UTF8)
                { HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false })
            {
                var keys = new[] { "persona", "aplicacion", "resultado" };
                parser.SetDelimiters(";"); Assert.Equal(keys.Length, parser.ReadFields()!.Length);
                var index = 0;
                while (!parser.EndOfData)
                {
                    Assert.True(index < csvExpected.Count, "El CSV no debe agregar filas fuera del conjunto canónico.");
                    var row = presenter.PresentRow(code, csvExpected[index++], keys, TimeZoneInfo.Utc);
                    Assert.Equal(keys.Select(key => row[key]), parser.ReadFields());
                }
                Assert.Equal(csvExpected.Count, index);
            }
            var allRows = await CanonicalRows(service, exportFilters);
            var generated = await service.GenerateAsync(new(code, "EXCEL", FiltersJson: JsonSerializer.Serialize(exportFilters)));
            var saved = await db.ReportRuns.AsNoTracking().SingleAsync(row => row.PublicId == generated.Id);
            Assert.True(generated.Status == "Completed", saved.Error);
            var content = (string)typeof(ReportService).GetMethod("BuildReportContent", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(service, [code, "Certificación SQL", "EXCEL", allRows, new[] { "persona", "aplicacion", "resultado" }, CanonicalKpis(allRows), null, null])!;
            using var original = new MemoryStream(Convert.FromBase64String(content["base64:".Length..]));
            await using var current = await store.OpenReadAsync(saved.Content);
            Assert.NotNull(current);
            Assert.Equal(ReadWorkbook(original), ReadWorkbook(current));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static Task<List<Dictionary<string, string>>> CanonicalRows(ReportService service, Dictionary<string, string> filters) =>
        (Task<List<Dictionary<string, string>>>)typeof(ReportService).GetMethod("BuildCertificationRowsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(service, [filters, null, null, int.MaxValue, CancellationToken.None, null])!;

    private static IReadOnlyDictionary<string, string> CanonicalKpis(List<Dictionary<string, string>> rows) =>
        (IReadOnlyDictionary<string, string>)typeof(ReportService).GetMethod("BuildReportKpis", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, ["CERT_CAMPAIGN_RESULTS", rows])!;

    private static string[] ReadWorkbook(Stream input)
    {
        using var archive = new ZipArchive(input, ZipArchiveMode.Read, true);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using var workbook = archive.GetEntry("xl/workbook.xml")!.Open();
        var names = XDocument.Load(workbook).Descendants(ns + "sheet").Select(sheet => sheet.Attribute("name")!.Value).ToArray();
        Assert.Equal(6, names.Length);
        var result = new List<string>();
        for (var index = 0; index < names.Length; index++)
        {
            result.Add(names[index]); using var stream = archive.GetEntry($"xl/worksheets/sheet{index + 1}.xml")!.Open();
            foreach (var row in XDocument.Load(stream).Descendants(ns + "row"))
            {
                var cells = row.Elements(ns + "c").ToArray();
                if (cells.FirstOrDefault()?.Value.StartsWith("Generado", StringComparison.Ordinal) == true) continue;
                result.Add(JsonSerializer.Serialize(cells.Select(cell => new { Type = cell.Attribute("t")?.Value, Value = cell.Value })));
            }
        }
        return result.ToArray();
    }
}
