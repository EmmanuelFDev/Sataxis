using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using SATAxis.Sap.Contracts;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public async Task SapCoincidentOriginChangeVerifiesOrBlocksPartialOutcomeWithoutChangingParent(bool role, bool grant, bool partial)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget();
        var today = DateTime.Today.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        SapRoleAssignment[] original = [new() { RoleName = "Z_P1", ValidFrom = today, ValidTo = "99991231" },
            new() { RoleName = "Z_S1", ValidFrom = today, ValidTo = "99991231", OriginFlag = grant ? "C" : "" },
            new() { RoleName = "Z_S2", ValidFrom = today, ValidTo = "99991231", OriginFlag = "C" }];
        if (partial) original = [..original, new() { RoleName = "Z_S1", ValidFrom = "20900101", ValidTo = "20901231" }];
        target.SetRoles(original);
        var seed = await ConfigureSapTaskAsync(fixture, target, role, partial ? "sapwritepfcgoriginpartial" : "sapwritepfcg");
        await using var db = fixture.CreateContext();
        (await db.TechnicalAccessResources.SingleAsync(x => x.ExternalReference == "Z_OBJETIVO")).ExternalReference = "Z_S1";
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        if (grant)
        {
            var source = TechnicalAccessAssignmentSourceContext.Justification("Manual", "hijo-coincidente", "Autorización directa independiente");
            var state = new TechnicalAccessAssignmentStateService(db);
            if (role) await state.SynchronizeRoleJustificationsAsync(seed.AccountId, task.ApplicationConnectorAccountRecipientId, seed.AccessId, [source], "Prueba");
            else await state.SynchronizePermissionJustificationsAsync(seed.AccountId, task.ApplicationConnectorAccountRecipientId, seed.AccessId, [source], "Prueba");
            task.RemediationType = role ? "GovernedRoleGrant" : "GovernedPermissionGrant";
            task.RecommendedAction = "Grant"; task.AssignmentSourcesSnapshotJson = JsonSerializer.Serialize(new[] { source });
            if (!role) db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = seed.AccessId, OperationType = "Grant", ExecutionMode = "InheritConnector" });
        }
        var row = await db.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId);
        row.Status = ExecutionQueueStatuses.Queued; row.LockedByWorkerName = ""; row.LockedUntil = null; row.Attempts = 0;
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        var claimed = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("worker-prueba", TimeSpan.FromMinutes(10)));
        var dispatcher = new ExecutionQueueJobDispatcher([new AccessImpactQueueJobHandler(SapService(db), null!, null!, null!, null!, null!, null!)],
            new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
        var completion = await dispatcher.ProcessAsync(claimed, new SapSqlRuntime(fixture, seed.QueueId), CancellationToken.None);
        Assert.True(completion.Success == !partial, completion.ErrorMessage);
        if (partial) Assert.False(completion.Retryable);
        await queue.CompleteOwnedByInternalIdAsync(claimed.Id, "worker-prueba", completion);
        await using var check = fixture.CreateContext();
        var savedTask = await check.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        Assert.Equal(partial ? "Failed" : "Verified", savedTask.Status);
        Assert.Equal(partial ? "Failed" : "Completed", (await check.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId)).Status);
        Assert.Null(await new ExecutionQueueService(check).ClaimNextAsync("worker-prueba", TimeSpan.FromMinutes(10)));
        Assert.Equal(1, target.Attempts);
        Assert.Single(await check.Set<SapRoleWriteAttempt>().ToArrayAsync());
        var expected = original.Select(x => new SapRoleAssignment { RoleName = x.RoleName, ValidFrom = x.ValidFrom, ValidTo = x.ValidTo,
            OriginFlag = x.RoleName == "Z_S1" && x.ValidFrom == today ? grant ? "" : "C" : x.OriginFlag }).ToArray();
        Assert.True(SapRoleAssignmentValidation.AreEquivalent(expected, target.Roles));
        if (!partial) Assert.Equal(grant ? "Present" : "Absent", await ObservedAsync(check, seed));
        else
        {
            Assert.Contains("\"externalMutationStarted\":true", savedTask.ResultSummary);
            await Assert.ThrowsAsync<InvalidOperationException>(() => new ExecutionQueueService(check).RetryByInternalIdAsync(seed.QueueId));
            Assert.Equal(1, target.Attempts);
        }
    }
}
