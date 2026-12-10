using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPlatformModelGovernanceSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task PlatformApplicationAllowsItsWorkersHeartbeatAndProgressBeforeBusinessCommit(bool deletion)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        const string worker = "Worker de Plataforma";
        long taskId; long platformId; SysUser requester;
        await using (var setup = fixture.CreateContext())
        {
            var seeded = await SeedAsync(setup); requester = seeded.Requester; platformId = seeded.Platform.Id;
            if (deletion) await Lifecycle(setup, requester).DeleteTechnicalPlatformAsync(seeded.Platform.PublicId,
                operationReason: "Retirar la Plataforma Técnica");
            else
            {
                var node = JsonSerializer.SerializeToNode(PutTechnicalPlatformRequest.From(await ReadAsync(setup, seeded.Platform.PublicId)), Json)!.AsObject();
                node["description"] = "Aplicación aislada";
                node["operationReason"] = "Actualizar la descripción";
                await Service(setup, requester).SaveAsync(seeded.Platform.PublicId, node.Deserialize<PutTechnicalPlatformRequest>(Json)!);
            }
            var task = await setup.ExecutionQueueItems.SingleAsync();
            await ApproveAsync(setup, seeded.Approver, task);
            task.Status = ExecutionQueueStatuses.Running; task.LockedByWorkerName = worker;
            task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10); await setup.SaveChangesAsync(); taskId = task.Id;
        }
        await using var business = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(business, async ct =>
        {
            if (deletion) Assert.True((int)(await Lifecycle(business, requester).ApplyDeleteTechnicalPlatformByInternalIdAsync(platformId, taskId, ct)).Status < 400);
            else await Service(business, requester).ApplyByInternalTaskIdAsync(taskId, ct);
            await using var runtime = fixture.CreateContext(); var queue = new ExecutionQueueService(runtime);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await queue.HeartbeatByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10), deadline.Token);
            Assert.Equal(80, (await queue.UpdateOwnedProgressByInternalIdAsync(taskId, worker, TimeSpan.FromMinutes(10),
                new(80, 1, 1, "Plataforma aplicada"), deadline.Token))!.ProgressPercent);
        }, isolationLevel: IsolationLevel.Serializable);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PlatformRegistrationAllowsAnExistingWorkersHeartbeatBeforeBusinessCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        const string worker = "Worker de registro de Plataforma";
        SysUser requester; Guid platformId; long parentId;
        await using (var setup = fixture.CreateContext())
        {
            var seeded = await SeedAsync(setup); requester = seeded.Requester; platformId = seeded.Platform.PublicId;
            var parent = new ExecutionQueueItem { JobType = ExecutionQueueTypes.CertificationCampaign, EntityType = nameof(CertificationCampaignRun),
                EntityId = 1, Status = ExecutionQueueStatuses.Running, LockedByWorkerName = worker, LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10) };
            setup.Add(parent); await setup.SaveChangesAsync(); parentId = parent.Id;
        }
        await using var business = fixture.CreateContext();
        await SataxisEfTransaction.ExecuteAsync(business, async ct =>
        {
            var node = JsonSerializer.SerializeToNode(PutTechnicalPlatformRequest.From(await ReadAsync(business, platformId)), Json)!.AsObject();
            node["description"] = "Propuesta aislada";
            node["operationReason"] = "Actualizar la descripción";
            await Service(business, requester).SaveAsync(platformId, node.Deserialize<PutTechnicalPlatformRequest>(Json)!, ct);
            await using var runtime = fixture.CreateContext(); var queue = new ExecutionQueueService(runtime);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await queue.HeartbeatByInternalIdAsync(parentId, worker, TimeSpan.FromMinutes(10), deadline.Token);
            Assert.Equal(40, (await queue.UpdateOwnedProgressByInternalIdAsync(parentId, worker, TimeSpan.FromMinutes(10),
                new(40, 1, 1, "Propuesta registrada"), deadline.Token))!.ProgressPercent);
        }, isolationLevel: IsolationLevel.Serializable);
    }
}
