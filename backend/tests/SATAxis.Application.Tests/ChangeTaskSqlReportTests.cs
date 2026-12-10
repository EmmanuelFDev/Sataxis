using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ChangeTaskSqlReportTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ReportWindowsKeepCanonicalTaskLabelsOrderingAndTheDatabaseFallback()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" });
        for (var index = 0; index < 105; index++)
            db.Add(new ExecutionQueueItem { JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, EntityType = nameof(Person),
                OperationType = "Update", Status = index % 2 == 0 ? "Completed" : "Cancelled", ProgressMessage = $"Operación {104-index:D3}",
                PayloadJson = JsonSerializer.Serialize(new { entityName = $"Identidad {104-index:D3}" }),
                ResultJson = index % 3 == 0 ? "{\"extended\":true}" : "{}",
                AvailableAt = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero).AddTicks(index * 1000) });
        await db.SaveChangesAsync();
        var root = Path.Combine(Path.GetTempPath(), "sataxis-task-reports", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            foreach (var canonical in new[] { false, true })
            {
                var service = new ReportService(db, tasks: canonical ? new AccessChangeTaskApplicationService(db, new Actor()) : null, artifactStore: store);
                const string code = "LIST_ACCESS_CHANGE_TASKS", columns = "operacion,id_publico,accion,entidad,progreso,creado,inicio,estado";
                foreach (var sort in canonical ? new[] { "status", "identity" } : new[] { "estado", "createdAt" })
                {
                    var filters = new Dictionary<string, string> { ["selectedColumns"] = columns, ["sortBy"] = sort, ["sortDir"] = "desc" };
                    var method = typeof(ReportService).GetMethod("BuildAccessChangeTasksListRowsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                    var page = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filters), Page: 99999, PageSize: 25));
                    var expected = await (Task<List<Dictionary<string, string>>>)method.Invoke(service, [filters, int.MaxValue, CancellationToken.None, null])!;
                    Assert.Equal(105, page.Total); Assert.Equal(5, page.Page); Assert.Equal(5, page.Items.Count);
                    var keys = columns.Split(','); var presenter = new ReportValuePresenter();
                    var tail = expected.Skip(100).Select(row => presenter.PresentRow(code, row, keys, TimeZoneInfo.Utc));
                    Assert.Equal(tail.SelectMany(row => keys.Select(key => row[key])), page.Items.SelectMany(row => keys.Select(key => row[key])));
                }
                var generated = await service.GenerateAsync(new(code, "EXCEL", FiltersJson: JsonSerializer.Serialize(new { selectedColumns = columns })));
                var run = await db.ReportRuns.AsNoTracking().SingleAsync(row => row.PublicId == generated.Id);
                Assert.True(generated.Status == "Completed", run.Error);
                var preview = await new ReportWorkbookPreviewService(store).ReadAsync(run, 0, 2, 100);
                Assert.Equal(106, preview.Total); Assert.Equal(6, preview.Rows.Count);
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private sealed class Actor : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "reporte";
        public IReadOnlyList<string> Roles => [];
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de reporte";
        public string CorrelationId => "reporte-196";
        public string RequestPath => "/prueba";
        public string HttpMethod => "POST";
    }
}
