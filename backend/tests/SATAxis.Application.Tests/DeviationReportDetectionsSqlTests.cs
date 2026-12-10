using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class DeviationReportDetectionsSqlTests
{
    [Fact]
    public async Task DeviationReportKeepsFiveDetectionsAndCompleteHistoryExports()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var start = DateTimeOffset.Parse("2034-09-13T12:00:00Z");
        var person = new Person { EmployeeNumber = "DET-PERSON", FirstName = "Persona", LastName = "Histórica" };
        var platform = new TechnicalPlatform { Code = "DET-PLATFORM", Name = "Plataforma histórica" };
        var application = new BusinessApplication { Code = "DET-APP", Name = "Aplicación histórica" };
        var role = new TechnicalRole { Code = "DET-ROLE", Name = "Rol del desvío" };
        var trackingCase = new AccessDeviationCase
        {
            CaseNumber = "CASE-HISTORY", IdentityKey = "DET-PERSON", TargetKey = "DET-TARGET",
            Status = "InReview", DueDate = start.AddDays(10), DetectionCount = 5
        };
        AccessDeviation deviation;
        AccessDeviationDetection[] detections;
        await using (var setup = fixture.CreateContext())
        {
            setup.AddRange(person, platform, application, role, trackingCase,
                new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" });
            await setup.SaveChangesAsync();
            var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "detection-account" };
            setup.Accounts.Add(account);
            await setup.SaveChangesAsync();
            deviation = new AccessDeviation
            {
                DeviationNumber = "LEGACY-DEVIATION-NUMBER", AccessDeviationCaseId = trackingCase.Id,
                PersonId = person.Id, AccountId = account.Id, TechnicalPlatformId = platform.Id,
                BusinessApplicationId = application.Id, TechnicalRoleId = role.Id,
                Status = "Closed", Severity = "Low", Description = "Resumen mutable posterior",
                DueDate = start.AddDays(20), RecommendedAction = "Revisar el caso"
            };
            setup.AccessDeviations.Add(deviation);
            await setup.SaveChangesAsync();
            detections = Enumerable.Range(0, 5).Select(index => new AccessDeviationDetection
            {
                AccessDeviationCaseId = trackingCase.Id, AccessDeviationId = deviation.Id,
                OriginKey = $"origin-{index}", DetectedAt = start.AddMinutes(index), EvidenceAt = start.AddMinutes(index).AddSeconds(-20),
                ComparisonResult = "Missing", Severity = index == 0 ? "Critical" : "High",
                Description = $"Detección histórica {index}"
            }).ToArray();
            setup.AccessDeviationDetections.AddRange(detections);
            await setup.SaveChangesAsync();
            // La fecha mutable del desvío está fuera del intervalo de detección.
            await setup.AccessDeviations.Where(x => x.Id == deviation.Id).ExecuteUpdateAsync(setters =>
                setters.SetProperty(x => x.CreatedAt, start.AddYears(-1)).SetProperty(x => x.UpdatedAt, start.AddDays(1)));
        }

        var columns = "deteccion,detectado,evidencia_fecha,origen,resultado_comparacion,desvio,estado,severidad,descripcion,persona,legajo,cuenta,plataforma_tecnica,aplicacion,rol_permiso,vencimiento";
        var filters = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["selectedColumns"] = columns, ["reportTimeZone"] = "UTC", ["field_desvio"] = trackingCase.CaseNumber
        });
        var capture = new QueryCounter();
        var options = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(capture).Options;
        await using var db = new SataxisDbContext(options);
        var service = new ReportService(db);
        var request = new ReportQueryRequest("CERT_DEVIATIONS", start, start.AddMinutes(5), filters,
            Page: 1, PageSize: 2, SortBy: "detectado", SortDir: "asc");
        var first = await service.QueryAsync(request);
        var firstQueryCount = capture.Count;
        Assert.Equal(5, first.Total);
        Assert.Equal("5", first.Kpis["Detecciones"]);
        Assert.Equal("5", first.Kpis["Críticos/Altos"]);
        Assert.Equal("0", first.Kpis["Remediados"]);
        Assert.Equal("1", first.Kpis["Personas"]);
        Assert.Equal(2, first.Items.Count);
        Assert.Equal(detections[0].PublicId.ToString(), first.Items[0]["deteccion"]);
        Assert.Equal("Detección histórica 0", first.Items[0]["descripcion"]);
        Assert.Equal("Crítica", first.Items[0]["severidad"]);
        Assert.Equal("Faltante", first.Items[0]["resultado_comparacion"]);
        Assert.Equal("En revisión", first.Items[0]["estado"]);
        Assert.Equal("CASE-HISTORY", first.Items[0]["desvio"]);
        Assert.Equal("Persona Histórica", first.Items[0]["persona"]);
        Assert.Equal(person.EmployeeNumber, first.Items[0]["legajo"]);
        Assert.Equal("detection-account", first.Items[0]["cuenta"]);
        Assert.Equal(platform.Name, first.Items[0]["plataforma_tecnica"]);
        Assert.Equal(application.Name, first.Items[0]["aplicacion"]);
        Assert.Equal(role.Name, first.Items[0]["rol_permiso"]);
        Assert.Equal("2034-09-13 11:59:40 +00:00", first.Items[0]["evidencia_fecha"]);
        Assert.Equal("2034-09-23 12:00:00 +00:00", first.Items[0]["vencimiento"]);
        var second = await service.QueryAsync(request with { Page = 2 });
        var third = await service.QueryAsync(request with { Page = 3 });
        Assert.Equal(detections.Select(x => x.PublicId.ToString()), first.Items.Concat(second.Items).Concat(third.Items).Select(x => x["deteccion"]));
        var bounded = await service.QueryAsync(request with { DateFrom = start.AddMinutes(1), DateTo = start.AddMinutes(4), PageSize = 20 });
        Assert.Equal(4, bounded.Total);
        Assert.Equal(detections.Skip(1).Take(4).Select(x => x.PublicId.ToString()), bounded.Items.Select(x => x["deteccion"]));
        var filtered = await service.QueryAsync(request with
        {
            FiltersJson = JsonSerializer.Serialize(new Dictionary<string, string>
            {
                ["field_desvio"] = trackingCase.CaseNumber, ["severidad"] = "Critical", ["reportTimeZone"] = "UTC"
            })
        });
        Assert.Equal(1, filtered.Total);

        // Más de quinientas detecciones del mismo desvío: no colapsar por caso ni
        // limitar una exportación a la página visible o al límite legacy de 500.
        await using (var setup = fixture.CreateContext())
        {
            setup.AccessDeviationDetections.AddRange(Enumerable.Range(5, 500).Select(index => new AccessDeviationDetection
            {
                AccessDeviationCaseId = trackingCase.Id, AccessDeviationId = deviation.Id,
                OriginKey = $"origin-{index}", DetectedAt = start.AddMinutes(index), EvidenceAt = start.AddMinutes(index),
                ComparisonResult = "Missing", Severity = "High", Description = $"Detección histórica {index}"
            }));
            await setup.SaveChangesAsync();
        }
        capture.Count = 0;
        var all = await service.QueryAsync(request with { DateTo = start.AddDays(1), Page = 3, PageSize = 200 });
        Assert.Equal(505, all.Total);
        Assert.Equal(105, all.Items.Count);
        Assert.True(capture.Count <= firstQueryCount, "El aumento de detecciones no debe agregar consultas por fila.");
        var exporter = new SysUser { Username = "exportador-detecciones", IsActive = true };
        var exporterRole = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador", IsActive = true };
        db.AddRange(exporter, exporterRole);
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new SysUserRole { SysUserId = exporter.Id, SysRoleId = exporterRole.Id });
        await db.SaveChangesAsync();
        foreach (var format in new[] { "JSON", "CSV" })
        {
            var run = new ReportRun
            {
                RunNumber = "DET-" + Guid.NewGuid().ToString("N"), ReportCode = "CERT_DEVIATIONS",
                Format = format, DateFrom = start, DateTo = start.AddDays(1), FiltersJson = filters,
                Status = "Pending", ExportRequestId = Guid.NewGuid(), ExportQueueItemPublicId = Guid.NewGuid(),
                ExportRequestedBySysUserPublicId = exporter.PublicId
            };
            db.ReportRuns.Add(run);
            await db.SaveChangesAsync();
            var store = new CapturingStore();
            await new ReportService(db, artifactStore: store).GenerateExportAsync(
                run.PublicId, run.ExportQueueItemPublicId.Value, _ => Task.CompletedTask);
            Assert.Equal("Completed", run.Status);
            var content = store.Content;
            if (format == "JSON")
            {
                using var json = JsonDocument.Parse(content);
                Assert.Equal(505, json.RootElement.GetProperty("total").GetInt32());
                Assert.Equal(505, json.RootElement.GetProperty("rows").GetArrayLength());
                Assert.Equal(505, json.RootElement.GetProperty("rows").EnumerateArray()
                    .Select(x => x.GetProperty("deteccion").GetString()).Distinct().Count());
            }
            else
            {
                Assert.Equal(506, content.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
                Assert.Contains("Detección histórica 504", content, StringComparison.Ordinal);
            }
        }
    }

    private sealed class CapturingStore : IReportArtifactStore
    {
        public Task DeleteAsync(string reference, CancellationToken ct = default) => Task.CompletedTask;
        public string Content { get; private set; } = string.Empty;
        public Task<string> WriteAsync(Guid reportId, string format, string content, CancellationToken ct = default)
        {
            Content = content;
            return Task.FromResult("artifact:prueba-detecciones");
        }
        public async Task<string> WriteAsync(Guid reportId, string format,
            Func<Stream, CancellationToken, Task> write, CancellationToken ct = default)
        {
            await using var stream = new MemoryStream();
            await write(stream, ct);
            Content = System.Text.Encoding.UTF8.GetString(stream.ToArray());
            return "artifact:prueba-detecciones";
        }
        public Task<Stream?> OpenReadAsync(string reference, CancellationToken ct = default) =>
            Task.FromResult<Stream?>(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Content)));
    }

    private sealed class QueryCounter : DbCommandInterceptor
    {
        public int Count { get; set; }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Count++;
            return ValueTask.FromResult(result);
        }
    }
}
