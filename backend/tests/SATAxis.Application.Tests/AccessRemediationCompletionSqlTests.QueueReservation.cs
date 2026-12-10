using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Fact]
    public async Task FrozenQueueDefinitionAllowsTheClaimedWorkersHeartbeatBeforeBusinessCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false);
        await using var planning = fixture.CreateContext();
        var task = await planning.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        task.Status = AccessRemediationStatuses.PendingExecution; await planning.SaveChangesAsync();
        await SataxisEfTransaction.ExecuteAsync(planning, async ct =>
        {
            Assert.False(await AccessRemediationTaskDefinitionWriter.TryUpdateAsync(planning, task, _ =>
                throw new InvalidOperationException("Una reserva activa debe impedir reemplazar la definición."), ct));
            Assert.True(await AccessRemediationTaskDefinitionWriter.IsReservedAsync(planning, task, ct));
            await using var runtime = fixture.CreateContext();
            var queue = new ExecutionQueueService(runtime);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await queue.HeartbeatByInternalIdAsync(seed.QueueId, "worker-prueba", TimeSpan.FromMinutes(10), timeout.Token);
            var progress = await queue.UpdateOwnedProgressByInternalIdAsync(seed.QueueId, "worker-prueba", TimeSpan.FromMinutes(10),
                new(50, 1, 2, "Ejecución reservada con definición congelada"), timeout.Token);
            Assert.Equal(50, progress!.ProgressPercent);
        }, isolationLevel: IsolationLevel.Serializable);
        await using var verify = fixture.CreateContext();
        Assert.Equal("[]", (await verify.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId)).AssignmentSourcesSnapshotJson);
        Assert.Equal(50, (await verify.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId)).ProgressPercent);
    }
}
