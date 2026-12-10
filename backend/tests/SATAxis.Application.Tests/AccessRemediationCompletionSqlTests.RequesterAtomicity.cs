using System.Data;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OriginalRequesterResolutionDoesNotBlockTheRunningOriginHeartbeatBeforeCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false);
        await using var db = fixture.CreateContext(); var prepared = await PrepareRequesterCaseAsync(db, seed, "Parent", false);
        var origin = await db.ExecutionQueueItems.SingleAsync(x => x.Id == prepared.OriginId);
        origin.LockedByWorkerName = "worker-solicitante"; origin.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10);
        await db.SaveChangesAsync();
        var template = await db.AccessRemediationTasks.SingleAsync(x => x.Id == prepared.TaskId);
        var elapsed = Stopwatch.StartNew();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            db.Add(new AccessRemediationTask { TaskNumber = "SEGUNDA-SOLICITUD", RemediationType = "GovernedPermissionRevoke",
                AccountId = seed.AccountId, TechnicalPermissionId = seed.AccessId,
                RequiredApprovalCount = 1, GovernancePolicyIds = template.GovernancePolicyIds,
                Justification = "Motivo acreditado para probar la concurrencia",
                Status = AccessRemediationStatuses.PendingApproval, ApprovalOriginExecutionQueueItemId = origin.Id });
            await db.SaveChangesAsync(ct);
            await using var progress = fixture.CreateContext(); progress.Database.SetCommandTimeout(5);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var worker = new ExecutionQueueService(progress);
            await worker.HeartbeatByInternalIdAsync(origin.Id, "worker-solicitante", TimeSpan.FromMinutes(10), timeout.Token);
            Assert.NotNull(await worker.UpdateOwnedProgressByInternalIdAsync(origin.Id, "worker-solicitante", TimeSpan.FromMinutes(10),
                new(54, 0, 1, "Solicitante resuelto con transacción abierta", "solicitante"), timeout.Token));
            return true;
        }, isolationLevel: IsolationLevel.Serializable);
        _scheduledOutput.WriteLine($"Registro del solicitante y progreso con conexiones independientes: {elapsed.ElapsedMilliseconds} ms.");
        await using var check = fixture.CreateContext();
        Assert.Equal(54, (await check.ExecutionQueueItems.SingleAsync(x => x.Id == origin.Id)).ProgressPercent);
        Assert.All(await check.ApprovalWorkflows.ToArrayAsync(), flow => Assert.Equal(prepared.Requester.Id, flow.RequesterSysUserId));
    }
}
