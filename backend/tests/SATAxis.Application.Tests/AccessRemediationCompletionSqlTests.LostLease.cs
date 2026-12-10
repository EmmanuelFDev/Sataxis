using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task LostLeaseRevalidatesAndVerifiesTheFrozenOperation(bool externalAlreadyApplied, bool throughClaim)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using (var setup = fixture.CreateContext())
        {
            var task = await setup.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            var permission = await setup.TechnicalPermissions.SingleAsync(x => x.Id == seed.AccessId);
            var operations = await setup.TechnicalPermissionOperations.Where(x => x.TechnicalPermissionId == permission.Id).ToArrayAsync();
            operations.Single().IdempotencyMode = TechnicalPermissionIdempotencyModes.Executor;
            var connector = await setup.Connectors.Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == task.ConnectorId);
            var command = AccessImpactService.BuildRuntimeCommand(permission, operations, "Revoke", connector, []);
            var snapshot = AccessImpactService.BuildEffectiveOperationSnapshot(command, "Revoke");
            task.EffectiveOperationSnapshotJson = snapshot.Json; task.EffectiveOperationHash = snapshot.Hash;
            task.Status = AccessRemediationStatuses.Running;
            var item = await setup.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId);
            item.StartedAt = item.LastHeartbeatAt = item.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-20);
            item.PayloadJson = $"{{\"accessRemediationTaskId\":{task.Id},\"isDryRun\":false}}";
            if (externalAlreadyApplied)
                await setup.Database.ExecuteSqlRawAsync("ALTER ROLE [rol_retorno] DROP MEMBER [cuenta_retorno];");
            await setup.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var queue = new ExecutionQueueService(db);
            if (throughClaim) Assert.Null(await queue.ClaimNextAsync("worker-prueba", TimeSpan.FromMinutes(10)));
            else Assert.Equal(1, await queue.RecoverStaleRunningItemsAsync());
        }
        await using (var setup = fixture.CreateContext())
        {
            var item = await setup.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId);
            Assert.Equal(ExecutionQueueStatuses.Retry, item.Status);
            Assert.Equal(1, item.Attempts); Assert.Equal(3, item.MaxAttempts);
            // Sólo se adelanta el reloj del fixture aislado; no la instalación local.
            item.AvailableAt = DateTimeOffset.UtcNow;
            await setup.SaveChangesAsync();
        }
        await using (var db = fixture.CreateContext())
        {
            var queue = new ExecutionQueueService(db);
            var claimed = await queue.ClaimNextAsync("worker-prueba", TimeSpan.FromMinutes(10));
            Assert.NotNull(claimed); Assert.Equal(seed.QueueId, claimed.Id);
            Assert.Equal(2, claimed.Attempts); Assert.Equal(3, claimed.MaxAttempts);
            var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!);
            var result = await service.ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed));
            Assert.NotNull(result);
            Assert.True(result.Status == AccessRemediationStatuses.Verified, result.ResultJson + " | " + result.ErrorMessage);
            var completed = await queue.CompleteOwnedByInternalIdAsync(seed.QueueId, "worker-prueba",
                new CompleteExecutionQueueItemRequest(true, result.ResultJson) { ExpectedAttempt = 2 });
            Assert.Equal(ExecutionQueueStatuses.Completed, completed!.Status);
        }
        await using (var check = fixture.CreateContext())
        {
            Assert.Equal(TechnicalAccessAssignmentStates.Absent, await ObservedAsync(check, seed));
            Assert.Equal(0, await check.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM sys.database_role_members WHERE role_principal_id=DATABASE_PRINCIPAL_ID(N'rol_retorno') AND member_principal_id=DATABASE_PRINCIPAL_ID(N'cuenta_retorno')").SingleAsync());
        }
    }
}
