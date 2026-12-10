using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Configuration;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class GovernedSummaryHistoryWindowSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task LongHistoryKeepsOldActiveGrandchildrenAndReadsWithinWindows()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = SystemTimeZoneParameter.Key,Value = "America/Argentina/Buenos_Aires" });
        var role = new TechnicalRole { Code = "HISTORIA",Name = "Rol con historia extensa",MaterializationMode = TechnicalRoleMaterializationModes.LogicalContainer };
        db.Add(role); await db.SaveChangesAsync();
        var payload = JsonSerializer.Serialize(new { roleName = role.Name, preservedContext = new string('x',9000) });
        var roots = Enumerable.Range(0,1400).Select(i => new ExecutionQueueItem {
            QueueName = "benchmark-sin-worker",JobType = ExecutionQueueTypes.RoleModelApplication,OperationType = ExecutionOperationTypes.UpdateAttributes,
            EntityType = nameof(TechnicalRole),EntityId = role.Id,Status = i == 1399 ? ExecutionQueueStatuses.Queued : ExecutionQueueStatuses.Completed,
            PayloadJson = payload,FinishedAt = i == 1399 ? null : DateTimeOffset.UtcNow
        }).ToArray();
        db.AddRange(roots); await db.SaveChangesAsync();
        var unrelated=new ExecutionQueueItem { QueueName="benchmark-sin-worker",JobType=ExecutionQueueTypes.ReportGeneration,
            EntityType=nameof(TechnicalRole),EntityId=role.Id,Status=ExecutionQueueStatuses.Queued };
        db.Add(unrelated); await db.SaveChangesAsync();
        var child = new ExecutionQueueItem { QueueName = "benchmark-sin-worker",JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            ParentExecutionQueueItemId = roots[0].Id,Status = ExecutionQueueStatuses.Completed };
        db.Add(child); await db.SaveChangesAsync();
        db.Add(new ExecutionQueueItem { QueueName = "benchmark-sin-worker",JobType = ExecutionQueueTypes.GrantPermission,
            ParentExecutionQueueItemId = child.Id,Status = ExecutionQueueStatuses.Queued });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        // La página de una entidad no debe materializar más de 16 MiB de historia propia.
        var report = await new ReportService(db).QueryAsync(new("LIST_TECHNICAL_ROLES",PageSize:100,
            FiltersJson:JsonSerializer.Serialize(new { selectedColumns = "nombre,codigo,tareas_pendientes" })));
        Assert.Equal(1,report.Total); Assert.NotEmpty(Assert.Single(report.Items)["tareas_pendientes"]);
        var states = await GovernedOperationSummaryQuery.LatestByEntityAsync(db,nameof(TechnicalRole),new Dictionary<long,Guid>{{role.Id,role.PublicId}});
        var visible = states[role.Id]; Assert.Equal(2,visible.Count);
        Assert.Contains(visible,x => x.TaskId == roots[0].PublicId && x.ChildSummary.Active > 0);
        Assert.Contains(visible,x => x.TaskId == roots[^1].PublicId && x.IsPending);
        Assert.DoesNotContain(visible,x => x.TaskId == unrelated.PublicId);
        Assert.Equal(1403,await db.ExecutionQueueItems.CountAsync());
    }
}
