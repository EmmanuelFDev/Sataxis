using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class AccessChangeTaskPagingSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task SqlPagesAndTotalsMatchCanonicalLabelsWithoutLosingRows()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var statuses = new[] { "Completed", "Failed", "Queued", "Scheduled", "Paused", "Paused", "Cancelled", "Cancelled" };
        var rows = Enumerable.Range(1, 137).Select(i => new ExecutionQueueItem {
            QueueName = "benchmark-sin-worker", JobType = ExecutionQueueTypes.RoleModelApplication,
            EntityType = nameof(TechnicalRole), OperationType = "Update", EntityId = i,
            ProgressMessage = i % 2 == 0 ? "buscar-grupo" : "otro-grupo", Status = statuses[(i - 1) % statuses.Length],
            PayloadJson = JsonSerializer.Serialize(new { roleName = $"{(i % 3 == 0 ? "Ámbito" : "Equipo")} {i / 2:D4}", affectedPersons = i % 4 }),
            ResultJson = ((i - 1) % 8) switch { 4 => "{\"requiredApprovalCount\":3,\"approvalCount\":1}", 5 => "{\"Approved\":true}", 7 => "{\"extended\":\"false\"}", _ => "{}" }
        }).ToArray();
        db.AddRange(rows); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser());
        var full = await service.ListAsync(1, 300, null, null, sortBy: "createdAt");
        Assert.Equal(137, full.Total);
        Assert.Equal(Enumerable.Range(1, 137).Sum(i => i % 4), full.Totals.InitialScopeImpacts);
        Assert.Equal(rows.Count(x => x.Status == "Paused" && !x.ResultJson.Contains("true")), full.Totals.PendingApproval);
        Assert.Equal(rows.Count(x => x.Status is "Queued" or "Scheduled" || x.Status == "Paused" && x.ResultJson.Contains("true")), full.Totals.ApprovedReady);
        Assert.Equal(rows.Count(x => x.Status == "Failed"), full.Totals.RunningOrFailed);
        var ordering = typeof(AccessChangeTaskApplicationService).Assembly.GetType("SATAxis.Infrastructure.Operations.AccessChangeTaskDisplayOrdering", throwOnError: true)!
            .GetMethod("Order", BindingFlags.Public | BindingFlags.Static)!;
        foreach (var field in new[] { "identity", "status" }) foreach (var descending in new[] { false, true })
        {
            var expected = ((IEnumerable<AccessChangeTaskDto>)ordering.Invoke(null, [full.Items, field, descending])!).Select(x => x.Id).ToArray();
            var first = await service.ListAsync(1, 100, null, null, sortBy: field, sortDir: descending ? "desc" : "asc");
            var last = await service.ListAsync(2, 100, null, null, sortBy: field, sortDir: descending ? "desc" : "asc");
            Assert.Equal(expected, first.Items.Concat(last.Items).Select(x => x.Id));
            Assert.Equal(full.Totals, first.Totals); Assert.Equal(full.Totals, last.Totals);
        }
        var filtered = await service.ListAsync(1, 100, "buscar-grupo", "Completed,Failed", sortBy: "identity");
        Assert.Equal(rows.Count(x => x.ProgressMessage == "buscar-grupo" && x.Status is "Completed" or "Failed"), filtered.Total);
        Assert.All(filtered.Items, x => Assert.Contains(x.Status, new[] { "Completed", "Failed" }));
        Assert.Equal(0, (await service.ListAsync(1, 100, "sin-coincidencias", null, sortBy: "identity")).Total);
    }
}
