using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class WorkerControlAuditSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GlobalControlsAuditTheActorReasonBeforeAfterAndAffectedWorkWithoutCreatingGovernedTasks()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var queue = Service(db);
        await queue.GetSettingsAsync();
        var individual = new ExecutionQueueItem { QueueName = ExecutionQueueNames.Default, JobType = "ReportGeneration",
            Status = ExecutionQueueStatuses.Paused, PauseRequested = true, PauseReason = "Pausa individual" };
        var pending = new ExecutionQueueItem { QueueName = ExecutionQueueNames.Default, JobType = "ReportGeneration", Status = ExecutionQueueStatuses.Queued };
        db.AddRange(individual, pending); await db.SaveChangesAsync();
        Assert.True((await queue.PauseGlobalAsync("Mantenimiento de prueba")).Paused);
        Assert.Equal(ExecutionQueueStatuses.Paused, pending.Status);
        Assert.False((await queue.ResumeGlobalAsync("Fin del mantenimiento")).Paused);
        Assert.Equal(ExecutionQueueStatuses.Queued, pending.Status);
        Assert.Equal(ExecutionQueueStatuses.Paused, individual.Status); Assert.Equal("Pausa individual", individual.PauseReason);
        await queue.ReloadConfigurationAsync("Aplicar configuración vigente");
        var audits = await db.AuditLogs.OrderBy(x => x.Id).ToArrayAsync(); Assert.Equal(3, audits.Length);
        Assert.Equal(new[] { "Pause", "Resume", "Reload" }, audits.Select(x => x.Action));
        foreach (var audit in audits)
        {
            Assert.Equal("WorkerSettings", audit.TargetEntityType); Assert.Equal(PartialUpdateSqlFixture.CurrentUser().Username, audit.Username);
            Assert.NotEmpty(audit.Justification); Assert.NotEmpty(audit.OldValuesJson); Assert.NotEmpty(audit.NewValuesJson);
            Assert.Equal("Success", audit.Result); Assert.NotEmpty(audit.CorrelationId);
        }
        Assert.Contains("Mantenimiento de prueba", audits[0].Justification);
        Assert.Equal("Fin del mantenimiento", audits[1].Justification);
        Assert.Equal("Aplicar configuración vigente", audits[2].Justification);
        using var beforePause = JsonDocument.Parse(audits[0].OldValuesJson);
        using var afterPause = JsonDocument.Parse(audits[0].NewValuesJson);
        Assert.False(beforePause.RootElement.GetProperty("Paused").GetBoolean());
        Assert.True(afterPause.RootElement.GetProperty("Profile").GetProperty("Paused").GetBoolean());
        Assert.Equal(1, afterPause.RootElement.GetProperty("AffectedWorkCount").GetInt32());
        Assert.Equal(2, await db.ExecutionQueueItems.CountAsync());
        Assert.Empty(await db.AccessChangeEntitySnapshots.ToArrayAsync()); Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
        // También debe existir auditoría cuando no hay trabajos que generen logs operativos.
        individual.IsDeleted = true; pending.IsDeleted = true; await db.SaveChangesAsync();
        await queue.PauseGlobalAsync("Sin trabajos pendientes");
        Assert.Equal(4, await db.AuditLogs.CountAsync());
        Assert.Contains("Sin trabajos pendientes", (await db.AuditLogs.OrderBy(x => x.Id).LastAsync()).Justification);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task EveryGlobalControlRollsBackSettingsQueueLogsAndVersionWhenAuditFails()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using (var prepare = fixture.CreateContext())
        {
            await Service(prepare).GetSettingsAsync();
            prepare.Add(new ExecutionQueueItem { QueueName = ExecutionQueueNames.Default, JobType = "ReportGeneration", Status = ExecutionQueueStatuses.Queued });
            await prepare.SaveChangesAsync();
        }
        foreach (var action in new[] { "Pause", "Resume", "Reload" })
        {
            if (action == "Resume")
            {
                await using var prepare = fixture.CreateContext(); await Service(prepare).PauseGlobalAsync("Preparación de prueba");
            }
            var before = await SnapshotAsync(fixture);
            await using (var db = fixture.CreateContext())
            {
                var queue = Service(db, new FailingAudit());
                await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(queue, action));
            }
            Assert.Equal(before, await SnapshotAsync(fixture));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GlobalControlsRejectMissingAuditBeforeChangingTheWorker()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using (var db = fixture.CreateContext()) await Service(db).GetSettingsAsync();
        var before = await SnapshotAsync(fixture);
        foreach (var action in new[] { "Pause", "Resume", "Reload" })
        {
            await using var db = fixture.CreateContext();
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(new ExecutionQueueService(db), action));
            Assert.Contains("auditoría", failure.Message);
        }
        Assert.Equal(before, await SnapshotAsync(fixture));
    }

    private static ExecutionQueueService Service(SataxisDbContext db, IAuditWriter? audit = null)
        => new(db, PartialUpdateSqlFixture.CurrentUser(), audit ?? PartialUpdateSqlFixture.Audit(db));

    private static Task<WorkerRuntimeSettingsDto> ApplyAsync(ExecutionQueueService queue, string action) => action switch
    {
        "Pause" => queue.PauseGlobalAsync("Prueba de auditoría"),
        "Resume" => queue.ResumeGlobalAsync("Prueba de auditoría"),
        "Reload" => queue.ReloadConfigurationAsync("Prueba de auditoría"),
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    private static async Task<string> SnapshotAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        return JsonSerializer.Serialize(new
        {
            Parameters = await db.SystemParameters.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync(),
            Queue = await db.ExecutionQueueItems.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync(),
            Logs = await db.ExecutionQueueItemLogs.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync(),
            Audit = await db.AuditLogs.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync()
        });
    }

    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
}
