using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationSqlReportTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task PageKeysKeepGlobalIndicatorsAndDoNotReadEvidenceOutsideTheRequestedPage()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "CERT-PAGE", FirstName = "Nombre actual", LastName = "Persona" };
        var campaign = new CertificationCampaign { Code = "CERT-PAGE", Name = "Página de Certificación" };
        db.AddRange(person, campaign, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        await db.SaveChangesAsync();
        var instant = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "CERT-PAGE-1",
            StartedAt = instant, Status = CertificationCampaignRunStatuses.PendingVerification,
            ScopeSnapshotJson = JsonSerializer.Serialize(new { personContexts = new[] {
                new CertificationPersonContextSnapshot(person.Id, person.PublicId, null,
                    "Identidad histórica", person.EmployeeNumber, instant, [], [], []) } }) };
        db.Add(run); await db.SaveChangesAsync();
        string[] results = ["Compliant", "Missing", "NotApplicable", "NotEvaluable"];
        var items = Enumerable.Range(0, 80).Select(index => new CertificationItem
        {
            CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id, PersonId = person.Id,
            SequenceNumber = index + 1, CanonicalAccessKey = $"CERT-PAGE-{index}", AccessComparisonResult = results[index % results.Length],
            CreatedAt = instant.AddSeconds(index), AccessDisplayName = "Acceso histórico",
            AccessEvaluationEvidenceJson = index == 79 ? JsonSerializer.Serialize(new { unused = new string('x', 6_100_000) }) : "{}"
        }).ToArray();
        db.AddRange(items); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service = new ReportService(db);
        const string code = "CERT_CAMPAIGN_RESULTS";
        const string selected = "item,persona,legajo,resultado,resultado_codigo,creado";
        var filters = new Dictionary<string, string> { ["runId"] = run.PublicId.ToString(), ["selectedColumns"] = selected,
            ["sortBy"] = "persona", ["sortDir"] = "desc", ["reportTimeZone"] = "UTC", ["customReportName"] = "Página histórica" };
        await db.Database.OpenConnectionAsync();
        var connection = (SqlConnection)db.Database.GetDbConnection();
        connection.StatisticsEnabled = true; connection.ResetStatistics();
        var invalidFilters = new Dictionary<string, string>(filters) { ["sortBy"] = "item" };
        await Assert.ThrowsAsync<ArgumentException>(() => service.QueryAsync(new(code,
            FiltersJson: JsonSerializer.Serialize(invalidFilters), PageSize: 25)));
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 6_100_000,
            "Un orden inválido debe rechazarse antes de recorrer la evidencia.");
        connection.ResetStatistics();
        var actual = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filters), PageSize: 25));
        var pageBytes = Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]);
        Assert.Equal(80, actual.Total); Assert.Equal(25, actual.Items.Count);
        Assert.True(pageBytes < 6_100_000,
            "La página no debe leer la evidencia del Ítem más antiguo que quedó fuera de sus claves.");
        filters["column_resultado_codigo"] = "Missing";
        connection.ResetStatistics();
        var narrowed = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filters), PageSize: 25));
        Assert.Equal(20, narrowed.Total);
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 6_100_000);
        // La forma por defecto también debe coincidir con la ruta canónica.
        // Retirar del fixture el cuerpo auxiliar ya verificado permite ejecutar
        // esa ruta completa sin convertir esta comprobación en otra prueba de capacidad.
        await db.CertificationItems.Where(item => item.Id == items[79].Id)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.AccessEvaluationEvidenceJson, "{}"));
        filters.Remove("column_resultado_codigo");
        var expected = await CanonicalRows(service, filters);
        var presenter = new ReportValuePresenter();
        var selectedKeys = selected.Split(',');
        Assert.Equal(expected.Take(25).SelectMany(row => selectedKeys.Select(key => presenter.PresentRow(code, row, selectedKeys, TimeZoneInfo.Utc)[key])),
            actual.Items.SelectMany(row => selectedKeys.Select(key => row[key])));
        Assert.Equal(CanonicalKpis(expected).OrderBy(pair => pair.Key), actual.Kpis.OrderBy(pair => pair.Key));
        var matching = expected.Where(row => row["resultado_codigo"] == "Missing").ToList();
        Assert.Equal(CanonicalKpis(matching).OrderBy(pair => pair.Key), narrowed.Kpis.OrderBy(pair => pair.Key));
        var canonicalFilters = new Dictionary<string, string>(filters) { ["column_campaña"] = campaign.Name };
        var complete = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(canonicalFilters), PageSize: 25));
        Assert.Equal(JsonSerializer.Serialize(complete.Items), JsonSerializer.Serialize(actual.Items));
        canonicalFilters["column_resultado_codigo"] = "Missing";
        var completeMissing = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(canonicalFilters), PageSize: 25));
        Assert.Equal(JsonSerializer.Serialize(completeMissing.Items), JsonSerializer.Serialize(narrowed.Items));
        filters.Remove("selectedColumns");
        var defaultPage = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filters), PageSize: 25));
        filters["column_campaña"] = campaign.Name;
        var canonicalPage = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filters), PageSize: 25));
        Assert.Equal(defaultPage.Total, canonicalPage.Total);
        Assert.Equal(JsonSerializer.Serialize(defaultPage.Items), JsonSerializer.Serialize(canonicalPage.Items));
        Assert.Equal(defaultPage.Kpis.OrderBy(pair => pair.Key), canonicalPage.Kpis.OrderBy(pair => pair.Key));
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task RankedPageKeysPreserveCanonicalIdentityCampaignAndInstantOrdering()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var names = new[] { "  Álvarez  ", "Zapata", "Sin persona vinculada", "Cuenta sin persona" };
        var people = names.Select((name, index) =>
            new Person { EmployeeNumber = $"RANK-{names.Length - index}", FirstName = "Nombre actual " + index,
                Email = $"rank-only-{index}@example.invalid" }).ToArray();
        var campaigns = new[] { "Zeta", "Álamo" }.Select((name, index) =>
            new CertificationCampaign { Code = "RANK-" + index, Name = name }).ToArray();
        db.AddRange(people); db.AddRange(campaigns);
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        await db.SaveChangesAsync();
        var instant = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        var historicalNumbers = people.Select(person => person.EmployeeNumber).ToArray();
        historicalNumbers[2] = "Cuenta sin persona";
        historicalNumbers[3] = historicalNumbers[1];
        var runs = campaigns.Select((campaign, index) => new CertificationCampaignRun
        {
            CertificationCampaignId = campaign.Id, RunNumber = "RANK-" + index,
            StartedAt = instant.AddDays(index), FinishedAt = index == 0 ? null : instant.AddDays(3),
            Status = CertificationCampaignRunStatuses.PendingVerification,
            ScopeSnapshotJson = JsonSerializer.Serialize(new { personContexts = people.Select((person, personIndex) =>
                new CertificationPersonContextSnapshot(person.Id, person.PublicId, null, names[personIndex],
                    historicalNumbers[personIndex], instant, [], [], [])) })
        }).ToArray();
        db.AddRange(runs); await db.SaveChangesAsync();
        var comparisons = new[] { "Compliant", "Missing", "missing", "NotApplicable", "NotEvaluable", "Unmapped", "EXCESS", "Forbidden" };
        db.AddRange(runs.SelectMany((run, runIndex) => people.Select((person, index) => new CertificationItem
        {
            CertificationCampaignId = run.CertificationCampaignId, CertificationCampaignRunId = run.Id,
            PersonId = person.Id, SequenceNumber = index + 1, CanonicalAccessKey = $"RANK-{run.Id}-{index}",
            AccessComparisonResult = comparisons[runIndex * people.Length + index], CreatedAt = instant.AddSeconds(index), AccessDisplayName = "Acceso histórico"
        })));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service = new ReportService(db);
        var presenter = new ReportValuePresenter();
        const string code = "CERT_CAMPAIGN_RESULTS";
        var keys = new[] { "persona", "legajo", "campaña", "inicio_ejecucion", "fin_ejecucion", "resultado" };
        foreach (var sort in keys)
        foreach (var direction in new[] { "asc", "desc" })
        {
            var filters = new Dictionary<string, string> { ["sortBy"] = sort, ["sortDir"] = direction,
                ["selectedColumns"] = string.Join(',', keys) };
            List<Dictionary<string, string>>? expected = null;
            foreach (var pageNumber in new[] { 1, 2 })
            {
                var page = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filters), Page: pageNumber, PageSize: 4));
                expected ??= await CanonicalRows(service, filters);
                Assert.Equal(expected.Count, page.Total);
                Assert.Equal(expected.Skip((pageNumber - 1) * 4).Take(4).SelectMany(row => keys.Select(key => presenter.PresentRow(code, row, keys, TimeZoneInfo.Utc)[key])),
                    page.Items.SelectMany(row => keys.Select(key => row[key])));
                Assert.Equal(CanonicalKpis(expected).OrderBy(pair => pair.Key), page.Kpis.OrderBy(pair => pair.Key));
            }
        }
        // El filtro general Persona también busca correo/Cuenta; no equivale
        // al filtro de una columna Persona y debe conservar ese alcance.
        foreach (var (filter, value) in new[] { ("persona", people[2].Email!), ("column_persona", "Zapata"),
            ("column_resultado", "Faltante"), ("resultado", "missing"), ("estado_tecnico", "No evaluable") })
        {
            var filtered = new Dictionary<string, string> { [filter] = value, ["sortBy"] = "persona",
                ["selectedColumns"] = string.Join(',', keys) };
            var page = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filtered), PageSize: 2));
            var expected = await CanonicalRows(service, filtered);
            Assert.NotEmpty(expected); Assert.Equal(expected.Count, page.Total);
            Assert.Equal(expected.Take(2).SelectMany(row => keys.Select(key => presenter.PresentRow(code, row, keys, TimeZoneInfo.Utc)[key])),
                page.Items.SelectMany(row => keys.Select(key => row[key])));
        }
        // FirstText descarta estos marcadores y recupera otra fuente histórica
        // o la Persona actual. El camino rápido no debe tratarlos como nombres.
        names[2] = "—";
        var fallbackSnapshot = JsonSerializer.Serialize(new { personContexts = people.Select((person, index) =>
            new CertificationPersonContextSnapshot(person.Id, person.PublicId, null, names[index], historicalNumbers[index], instant, [], [], [])) });
        foreach (var run in runs)
            await db.CertificationCampaignRuns.Where(row => row.Id == run.Id).ExecuteUpdateAsync(update =>
                update.SetProperty(row => row.ScopeSnapshotJson, fallbackSnapshot));
        var fallbackFilters = new Dictionary<string, string> { ["sortBy"] = "persona", ["sortDir"] = "desc", ["selectedColumns"] = string.Join(',', keys) };
        var fallbackPage = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(fallbackFilters), Page: 2, PageSize: 2));
        var fallbackExpected = await CanonicalRows(service, fallbackFilters);
        Assert.Equal(fallbackExpected.Skip(2).Take(2).SelectMany(row => keys.Select(key => presenter.PresentRow(code, row, keys, TimeZoneInfo.Utc)[key])),
            fallbackPage.Items.SelectMany(row => keys.Select(key => row[key])));
    }
}
