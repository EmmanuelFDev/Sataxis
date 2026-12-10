using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueOperationalTests
{
    [Fact]
    public async Task RetryUsesTheLatestWorkerPhaseWhenGovernedFailureHasNoSummary()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = await AddRemediationJobAsync(db, "FASE-WORKER", 101, 201, 301, technicalPermissionId: 401);
        var task = await db.AccessRemediationTasks.SingleAsync();
        item.Status = ExecutionQueueStatuses.Failed;
        item.Attempts = 1;
        item.ResultJson = "{\"phase\":\"AntesDePlataforma\"}";
        task.Status = AccessRemediationStatuses.Failed;
        task.ResultSummary = "";
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        Assert.Null((await queue.GetByInternalIdAsync(item.Id))!.RetryBlockReason);
        await queue.RetryByInternalIdAsync(item.Id);
        Assert.Equal(item.ResultJson, task.ResultSummary);
        Assert.Equal(AccessRemediationStatuses.PendingExecution, task.Status);
        Assert.Equal(ExecutionQueueStatuses.Retry, item.Status);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task WorkerFailureKeepsPhaseEvidenceInGovernedTaskWithoutReplacingExistingEvidence(bool alreadyFailed, bool hasPriorEffect)
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var item = await AddRemediationJobAsync(db, "PREFLIGHT", 101, 201, 301, technicalPermissionId: 401);
        var task = await db.AccessRemediationTasks.SingleAsync();
        const string beforePlatform = "{\"phase\":\"AntesDePlataforma\",\"decision\":\"Resolver los destinos\"}";
        const string priorEffect = "{\"externalMutationStarted\":true}";
        item.Attempts = 1;
        item.Status = alreadyFailed ? ExecutionQueueStatuses.Failed : ExecutionQueueStatuses.Running;
        item.ResultJson = alreadyFailed ? beforePlatform : "{}";
        item.LockedByWorkerName = alreadyFailed ? "" : "worker";
        if (alreadyFailed) task.Status = AccessRemediationStatuses.Failed;
        if (hasPriorEffect) task.ResultSummary = priorEffect;
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        await queue.CompleteByInternalIdAsync(item.Id, new CompleteExecutionQueueItemRequest(false,
            ResultJson: beforePlatform, ErrorMessage: "El paquete espera sus identidades", Retryable: false));
        Assert.Equal(hasPriorEffect ? priorEffect : beforePlatform, task.ResultSummary);
        var logCount = await db.ExecutionQueueItemLogs.CountAsync();
        await queue.CompleteByInternalIdAsync(item.Id, new CompleteExecutionQueueItemRequest(false));
        Assert.Equal(logCount, await db.ExecutionQueueItemLogs.CountAsync());
        if (hasPriorEffect)
            await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RetryByInternalIdAsync(item.Id));
        else
        {
            await queue.RetryByInternalIdAsync(item.Id);
            Assert.Equal(AccessRemediationStatuses.PendingExecution, task.Status);
            Assert.Equal(ExecutionQueueStatuses.Retry, item.Status);
        }
    }

    [Fact]
    public async Task PackageWaitsForEveryOriginIdentityWithoutAttemptsOrUnrelatedWork()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        // El acceso tiene mayor prioridad que las consultas, como en el despacho real.
        var grant = await AddRemediationJobAsync(db, "PAQUETE", 101, 201, 301, technicalPermissionId: 401);
        var first = await AddRemediationJobAsync(db, "IDENTIDAD-AD", 101, 201, 301, remediationType: "GovernedAccountResolveOrLink");
        var second = await AddRemediationJobAsync(db, "IDENTIDAD-SQL", 102, 202, 302, remediationType: "GovernedAccountResolveOrLink");
        var otherOrigin = await AddRemediationJobAsync(db, "OTRA-OPERACION", 103, 203, 303, remediationType: "GovernedAccountResolveOrLink");
        var otherPerson = await AddRemediationJobAsync(db, "OTRA-PERSONA", 104, 204, 304, remediationType: "GovernedAccountResolveOrLink");
        var origin = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = ExecutionQueueStatuses.Completed };
        var unrelatedOrigin = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = ExecutionQueueStatuses.Completed };
        db.AddRange(origin, unrelatedOrigin);
        await db.SaveChangesAsync();
        foreach (var task in await db.AccessRemediationTasks.ToListAsync())
        {
            task.PersonId = task.Id == otherPerson.EntityId ? 502 : 501;
            db.Add(new AccessRemediationTaskOrigin { AccessRemediationTaskId = task.Id,
                ExecutionQueueItemId = task.Id == otherOrigin.EntityId ? unrelatedOrigin.Id : origin.Id });
        }
        grant.PriorityWeight = 30;
        first.PriorityWeight = second.PriorityWeight = 40;
        otherOrigin.Status = otherPerson.Status = ExecutionQueueStatuses.Paused;
        await db.SaveChangesAsync();

        var queue = new ExecutionQueueService(db);
        Assert.Equal(first.PublicId, (await queue.ClaimNextAsync("identidad-ad", TimeSpan.FromMinutes(10)))!.PublicId);
        Assert.Equal(first.Id, grant.WaitingForExecutionQueueItemId);
        Assert.Equal(0, grant.Attempts);
        Assert.Equal(second.PublicId, (await queue.ClaimNextAsync("identidad-sql", TimeSpan.FromMinutes(10)))!.PublicId);
        Assert.Null(await queue.ClaimNextAsync("acceso", TimeSpan.FromMinutes(10)));
        await queue.CompleteOwnedByInternalIdAsync(first.Id, "identidad-ad", new CompleteExecutionQueueItemRequest(true));
        Assert.Null(await queue.ClaimNextAsync("acceso", TimeSpan.FromMinutes(10)));
        Assert.Equal(second.Id, grant.WaitingForExecutionQueueItemId);
        Assert.Equal(ExecutionQueueWaitingReasonCodes.ExternalIdentityPending, grant.WaitingReasonCode);
        Assert.Equal(0, grant.Attempts);
        await queue.CompleteOwnedByInternalIdAsync(second.Id, "identidad-sql", new CompleteExecutionQueueItemRequest(true));
        Assert.Equal(grant.PublicId, (await queue.ClaimNextAsync("acceso", TimeSpan.FromMinutes(10)))!.PublicId);
        Assert.Equal(1, grant.Attempts);
        Assert.Null(grant.WaitingForExecutionQueueItemId);
        Assert.Empty(grant.WaitingReasonCode);
        Assert.Equal(0, otherOrigin.Attempts);
        Assert.Equal(0, otherPerson.Attempts);
    }

    [Theory]
    [InlineData(ExecutionQueueStatuses.Paused, true)]
    [InlineData(ExecutionQueueStatuses.Failed, false)]
    [InlineData(ExecutionQueueStatuses.Cancelled, false)]
    public async Task IdentityDependencyWaitsOnlyWhileWorkCanContinue(string status, bool waits)
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var grant = await AddRemediationJobAsync(db, "ACCESO", 101, 201, 301, technicalPermissionId: 401);
        var identity = await AddRemediationJobAsync(db, "IDENTIDAD", 102, 202, 302, remediationType: "GovernedAccountResolveOrLink");
        var origin = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = ExecutionQueueStatuses.Completed };
        db.Add(origin);
        await db.SaveChangesAsync();
        foreach (var task in await db.AccessRemediationTasks.ToListAsync())
        {
            task.PersonId = 501;
            db.Add(new AccessRemediationTaskOrigin { AccessRemediationTaskId = task.Id, ExecutionQueueItemId = origin.Id });
        }
        identity.Status = status;
        await db.SaveChangesAsync();
        var claimed = await new ExecutionQueueService(db).ClaimNextAsync("acceso", TimeSpan.FromMinutes(10));
        Assert.Equal(waits, claimed is null);
        Assert.Equal(waits ? 0 : 1, grant.Attempts);
        Assert.Equal(status, identity.Status);
        Assert.Equal(0, identity.Attempts);
        // El claim no verifica identidades ni escribe en plataformas. La ejecución conserva
        // el preflight obligatorio y rechazará una identidad fallida o ausente.
    }
}
