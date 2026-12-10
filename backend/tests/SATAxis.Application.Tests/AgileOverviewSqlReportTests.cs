using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AgileOverviewSqlReportTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task OverviewKeepsRootPageGroupsDescendantsNameMatchingAndOrdinalOrdering()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var tribes = Enumerable.Range(0, 120).Select(index => new AgileTribe { Code = $"TR-{index:D3}",
            Name = index < 2 ? "Duplicada" : index % 2 == 0 ? $"Árbol {index:D3}" : $"Zeta {index:D3}", Status = index % 3 == 0 ? "Inactive" : "Active" }).ToArray();
        db.AddRange(tribes); db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key, Value = "UTC" }); await db.SaveChangesAsync();
        db.AddRange(tribes.Select((tribe, index) => new AgileSquad { Code = $"SQ-{index:D3}", Name = $"Equipo {119-index:D3}",
            TribeId = tribe.Id, TribeCode = tribe.Code, TribeName = tribe.Name, Status = index % 2 == 0 ? "Inactive" : "Active" }));
        db.AddRange(new AgileChapter { Code = "CH-REPORT", Name = "Capítulo" }, new AgileGuild { Code = "GU-REPORT", Name = "Gremio" });
        await db.SaveChangesAsync();
        var root = Path.Combine(Path.GetTempPath(), "sataxis-agile-overview-reports", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            var service = new ReportService(db, agileEnterprise: new AgileEnterpriseService(db, null!), artifactStore: store,
                currentSysUser: await ReportSourceTestActor.CreateAsync(db, "LIST_AGILE_OVERVIEW", "LIST_AGILE_ROLES"));
            const string code = "LIST_AGILE_OVERVIEW", columns = "nombre,codigo,tipo,tareas_pendientes,estado";
            foreach (var (kind, sort, direction) in new[] { ("", "kind", "asc"), ("", "kind", "desc"), ("Tribe", "name", "desc"),
                ("Squad", "status", "asc"), ("inexistente", "name", "asc") })
            {
                var filters = new Dictionary<string, string> { ["selectedColumns"] = columns, ["kind"] = kind, ["sortBy"] = sort, ["sortDir"] = direction };
                var page = await service.QueryAsync(new(code, FiltersJson: JsonSerializer.Serialize(filters), Page: 99999, PageSize: 25));
                var method = typeof(ReportService).GetMethod("BuildAgileOverviewListRowsAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                var expected = await (Task<List<Dictionary<string, string>>>)method.Invoke(service, [filters, int.MaxValue, CancellationToken.None])!;
                Assert.Equal(expected.Count, page.Total);
                var keys = columns.Split(','); var presenter = new ReportValuePresenter();
                var tail = expected.Skip((page.Page - 1) * 25).Select(row => presenter.PresentRow(code, row, keys, TimeZoneInfo.Utc));
                Assert.Equal(tail.SelectMany(row => keys.Select(key => row[key])), page.Items.SelectMany(row => keys.Select(key => row[key])));
                if (kind.Length == 0 && direction == "asc")
                {
                    Assert.Equal(242, page.Total);
                    var generated = await service.GenerateAsync(new(code, "EXCEL", FiltersJson: JsonSerializer.Serialize(filters)));
                    var run = await db.ReportRuns.AsNoTracking().SingleAsync(row => row.PublicId == generated.Id);
                    Assert.True(generated.Status == "Completed", run.Error);
                    Assert.Equal(243, (await new ReportWorkbookPreviewService(store).ReadAsync(run, 0, 1, 100)).Total);
                }
            }
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
