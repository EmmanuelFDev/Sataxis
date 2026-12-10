using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class RiskSqlReportTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DetectionAndRemediationWindowsKeepDatesIndicatorsAndAllExportedRows()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "RISK-PERSON", FirstName = "Ana", LastName = "Pérez" };
        var tracking = new AccessDeviationCase { IdentityKey = "RISK-IDENTITY", TargetKey = "RISK-TARGET", CaseNumber = "DV-REPORT", Status = "Open" };
        db.AddRange(person, tracking, new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" }); await db.SaveChangesAsync();
        var deviation = new AccessDeviation { DeviationNumber = "DEV-REPORT", AccessDeviationCaseId = tracking.Id, PersonId = person.Id,
            RecommendedAction = "Regularizar el acceso", DeviationType = AccessDeviationTypes.MissingRequiredAccess };
        db.Add(deviation); await db.SaveChangesAsync();
        var instant = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);
        for (var index = 0; index < 105; index++)
        {
            db.Add(new AccessDeviationDetection { AccessDeviationId = deviation.Id, AccessDeviationCaseId = tracking.Id, OriginKey = $"ORIGIN-{index:D3}",
                Description = $"Detección {index:D3}", DetectedAt = instant.AddTicks(index * 1000), EvidenceAt = instant,
                ComparisonResult = "Missing", Severity = index % 2 == 0 ? "High" : "Low" });
            db.Add(new AccessRemediationTask { TaskNumber = $"TASK-{index:D3}", PersonId = person.Id, AccessDeviationId = deviation.Id,
                CreatedAt = instant.AddTicks(index * 1000), Status = index % 2 == 0 ? "Closed" : "Created",
                ResultSummary = index % 3 == 0 ? "Excepción aprobada" : "Pendiente", EvidenceReference = index % 5 == 0 ? "Referencia de evidencia" : "" });
        }
        await db.SaveChangesAsync();
        var root = Path.Combine(Path.GetTempPath(), "sataxis-risk-reports", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            var service = new ReportService(db, artifactStore: store); var presenter = new ReportValuePresenter();
            foreach (var (code, builder, columns, sort) in new[]
            {
                ("CERT_DEVIATIONS", "BuildDeviationRowsAsync", "deteccion,detectado,evidencia_fecha,origen,desvio,persona,legajo,tipo,severidad,estado,descripcion,recomendacion,evidencia", "detectado"),
                ("REMEDIATION", "BuildRemediationRowsAsync", "remediacion,persona,legajo,cuenta,aplicacion,rol_permiso,estado,resultado,evidencia,vence,creado", "estado")
            })
            {
                foreach (var direction in new[] { "asc", "desc" })
                {
                    var filters = new Dictionary<string, string> { ["selectedColumns"] = columns, ["sortBy"] = sort, ["sortDir"] = direction };
                    var page = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filters), Page: 99999, PageSize: 25));
                    var method = typeof(ReportService).GetMethod(builder, BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var expected = await (Task<List<Dictionary<string, string>>>)method.Invoke(service, [filters, null, null, int.MaxValue, CancellationToken.None, null])!;
                    var kpiMethod = typeof(ReportService).GetMethod("BuildReportKpis", BindingFlags.Static | BindingFlags.NonPublic)!;
                    var kpis = (IReadOnlyDictionary<string, string>)kpiMethod.Invoke(null, [code, expected])!;
                    // Guardar el Desvío ya crea su primera detección. Las otras
                    // 105 de esta fixture se agregan después y deben conservarse.
                    var total = code == "CERT_DEVIATIONS" ? 106 : 105;
                    Assert.Equal(total, page.Total); Assert.Equal(5, page.Page); Assert.Equal(total - 100, page.Items.Count);
                    Assert.Equal(kpis.OrderBy(pair => pair.Key), page.Kpis.OrderBy(pair => pair.Key));
                    var keys = columns.Split(','); var tail = expected.Skip(100).Select(row => presenter.PresentRow(code, row, keys, TimeZoneInfo.Utc));
                    Assert.Equal(tail.SelectMany(row => keys.Select(key => row[key])), page.Items.SelectMany(row => keys.Select(key => row[key])));
                }
                foreach (var format in new[] { "CSV", "EXCEL" })
                {
                    var generated = await service.GenerateAsync(new(code, format, FiltersJson: JsonSerializer.Serialize(new { selectedColumns = columns })));
                    var run = await db.ReportRuns.AsNoTracking().SingleAsync(row => row.PublicId == generated.Id);
                    Assert.True(generated.Status == "Completed", run.Error);
                    if (format == "EXCEL") Assert.Equal(code == "CERT_DEVIATIONS" ? 107 : 106, (await new ReportWorkbookPreviewService(store).ReadAsync(run, 1, 1, 100)).Total);
                    else
                    {
                        await using var stream = await store.OpenReadAsync(run.Content); using var reader = new StreamReader(stream!);
                        var content = await reader.ReadToEndAsync();
                        Assert.Contains(code == "REMEDIATION" ? "TASK-000" : "Detección 000", content);
                        Assert.Contains(code == "REMEDIATION" ? "TASK-104" : "Detección 104", content);
                    }
                }
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
