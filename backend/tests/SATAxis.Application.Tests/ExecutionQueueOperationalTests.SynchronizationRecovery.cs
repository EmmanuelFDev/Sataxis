using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueOperationalTests
{
    [Theory]
    [InlineData("GovernedAccountResolveOrLink")]
    [InlineData("GovernedApplicationConnectorAccountRecipientSynchronization")]
    [InlineData(AccessRemediationTypes.RecipientClosureVerification)]
    public async Task HistoricalReadOnlyTaskKeepsItsDiagnosticAndOffersRetryFromTheQueue(string remediationType)
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var job = await AddRemediationJobAsync(db, "LECTURA-HISTORICA", 101, 201, 301,
            remediationType: remediationType);
        const string historical = "{\"errorCode\":\"SQL_TRANSIENT_1205\",\"retryable\":true}";
        job.Status = ExecutionQueueStatuses.Failed;
        job.Attempts = 1;
        job.MaxAttempts = 1;
        job.ResultJson = historical;
        var task = await db.AccessRemediationTasks.SingleAsync(row => row.Id == job.EntityId);
        task.Status = AccessRemediationStatuses.Failed;
        task.ResultSummary = historical;
        await db.SaveChangesAsync();
        var dto = (await new ExecutionQueueService(db).GetByInternalIdAsync(job.Id))!;
        Assert.Null(dto.RetryBlockReason);
        Assert.True(ExecutionQueueActionPolicy.Evaluate(dto, true).CanRetry.Allowed);
        Assert.False(ExecutionQueueActionPolicy.Evaluate(dto, false).CanRetry.Allowed);
        Assert.Equal(historical, job.ResultJson);
        Assert.Equal(historical, task.ResultSummary);
        Assert.DoesNotContain("RelatedTaskRemediationType", JsonSerializer.Serialize(dto));
    }

    [Fact]
    public async Task NewSynchronizationOriginDoesNotInheritFailedQueriesOrPausedIdentitiesFromEarlierRequests()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var grant = await AddRemediationJobAsync(db, "ACCESO-REUTILIZADO", 101, 201, 301, technicalPermissionId: 401);
        var oldSync = await AddRemediationJobAsync(db, "CONSULTA-HISTORICA", 101, 201, 301,
            remediationType: "GovernedApplicationConnectorAccountRecipientSynchronization");
        var oldIdentity = await AddRemediationJobAsync(db, "IDENTIDAD-HISTORICA", 102, 202, 302,
            remediationType: "GovernedAccountResolveOrLink");
        var newSync = await AddRemediationJobAsync(db, "CONSULTA-VERIFICADA", 101, 201, 301,
            remediationType: "GovernedApplicationConnectorAccountRecipientSynchronization");
        var oldOrigin = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            Status = ExecutionQueueStatuses.Completed, EntityType = nameof(Person), EntityId = 501 };
        var newOrigin = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            Status = ExecutionQueueStatuses.Completed, EntityType = nameof(Person), EntityId = 501,
            RequestSource = "SATAxis.SincronizacionExplicita" };
        db.AddRange(oldOrigin, newOrigin);
        await db.SaveChangesAsync();
        foreach (var task in await db.AccessRemediationTasks.ToListAsync())
        {
            task.PersonId = 501;
            if (task.Id == oldSync.EntityId) task.Status = AccessRemediationStatuses.Failed;
            if (task.Id == newSync.EntityId) task.Status = AccessRemediationStatuses.Verified;
            db.Add(new AccessRemediationTaskOrigin { AccessRemediationTaskId = task.Id,
                ExecutionQueueItemId = task.Id == newSync.EntityId ? newOrigin.Id : oldOrigin.Id });
        }
        db.Add(new AccessRemediationTaskOrigin { AccessRemediationTaskId = grant.EntityId!.Value, ExecutionQueueItemId = newOrigin.Id });
        grant.ParentExecutionQueueItemId = newOrigin.Id;
        oldSync.Status = ExecutionQueueStatuses.Failed;
        oldIdentity.Status = ExecutionQueueStatuses.Paused;
        newSync.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        var claimed = await new ExecutionQueueService(db).ClaimNextAsync("recuperacion", TimeSpan.FromMinutes(10));
        Assert.Equal(grant.PublicId, claimed!.PublicId);
        Assert.Equal(ExecutionQueueStatuses.Failed, oldSync.Status);
        Assert.Equal(ExecutionQueueStatuses.Paused, oldIdentity.Status);
        Assert.Equal(0, oldSync.Attempts);
        Assert.Equal(0, oldIdentity.Attempts);

        var actor = new SysUser { Username = "reintento-alcance-vigente" };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator };
        db.AddInitialRoleGrants(role);
        db.AddRange(actor, role, new Person { Id = 501, EmployeeNumber = "ALCANCE-VIGENTE", FirstName = "Persona", LastName = "Prueba" });
        await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = actor.Id, SysRoleId = role.Id });
        var grantTask = await db.AccessRemediationTasks.SingleAsync(row => row.Id == grant.EntityId);
        grantTask.Status = AccessRemediationStatuses.Failed;
        grantTask.ResultSummary = grant.ResultJson = System.Text.Json.JsonSerializer.Serialize(new { externalMutationStarted = false,
            retryEvidence = new AccessRetryEvidence(1, false, false, false, null) });
        grant.Status = ExecutionQueueStatuses.Failed;
        grant.LockedUntil = null; grant.LockedByWorkerName = "";
        await db.SaveChangesAsync();
        var current = new TaskReferenceActor(actor);
        var queue = new ExecutionQueueService(db, current, PartialUpdateSqlFixture.Audit(db));
        var service = new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), null!, current, queue);
        var operational = (await service.GetOperationalAsync(grantTask.PublicId))!;
        Assert.Contains("no conserva su alcance", operational.QueueBlockReason);
        Assert.Empty(operational.SynchronizationPrerequisites);
        var count = await db.ExecutionQueueItems.CountAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.QueueAsync(grantTask.PublicId, new("Reintentar el alcance vigente")));
        Assert.Equal(count, await db.ExecutionQueueItems.CountAsync());
    }

    [Theory]
    [InlineData(AccessRemediationStatuses.Verified, true)]
    [InlineData(AccessRemediationStatuses.Failed, false)]
    [InlineData(AccessRemediationStatuses.Cancelled, false)]
    [InlineData(AccessRemediationStatuses.Rejected, false)]
    public async Task SynchronizationWaitsForAllPhysicalQueriesAndBlocksUnverifiedPackage(string finalState, bool canGrant)
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var grant = await AddRemediationJobAsync(db, "PAQUETE-CONSULTADO", 101, 201, 301, technicalPermissionId: 401);
        var first = await AddRemediationJobAsync(db, "CONSULTA-A", 101, 201, 301,
            remediationType: "GovernedApplicationConnectorAccountRecipientSynchronization");
        var second = await AddRemediationJobAsync(db, "CONSULTA-B", 102, 202, 302,
            remediationType: "GovernedApplicationConnectorAccountRecipientSynchronization");
        var unrelated = await AddRemediationJobAsync(db, "OTRA-CONSULTA", 103, 203, 303,
            remediationType: "GovernedApplicationConnectorAccountRecipientSynchronization");
        var origin = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = ExecutionQueueStatuses.Completed };
        db.Add(origin);
        await db.SaveChangesAsync();
        foreach (var task in await db.AccessRemediationTasks.Where(x => x.Id != unrelated.EntityId).ToListAsync())
        {
            task.PersonId = 501;
            db.Add(new AccessRemediationTaskOrigin { AccessRemediationTaskId = task.Id, ExecutionQueueItemId = origin.Id });
        }
        first.Status = ExecutionQueueStatuses.Completed;
        (await db.AccessRemediationTasks.SingleAsync(x => x.Id == first.EntityId)).Status = AccessRemediationStatuses.Verified;
        second.Status = unrelated.Status = ExecutionQueueStatuses.Paused;
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        Assert.Null(await queue.ClaimNextAsync("escritura", TimeSpan.FromMinutes(10)));
        Assert.Equal(0, grant.Attempts);
        Assert.Equal(second.Id, grant.WaitingForExecutionQueueItemId);
        Assert.Equal(ExecutionQueueWaitingReasonCodes.ExternalObservationPending, grant.WaitingReasonCode);
        second.Status = canGrant ? ExecutionQueueStatuses.Completed : ExecutionQueueStatuses.Failed;
        var secondTask = await db.AccessRemediationTasks.SingleAsync(x => x.Id == second.EntityId);
        secondTask.Status = finalState;
        secondTask.ErrorMessage = "Falta vincular una Cuenta receptora.";
        secondTask.ResultSummary = "La consulta terminó con su evidencia original.";
        await db.SaveChangesAsync();
        var claimed = await queue.ClaimNextAsync("escritura", TimeSpan.FromMinutes(10));
        Assert.Equal(canGrant, claimed is not null);
        Assert.Equal(canGrant ? 1 : 0, grant.Attempts);
        Assert.Equal(canGrant ? ExecutionQueueStatuses.Running : ExecutionQueueStatuses.Failed, grant.Status);
        Assert.Equal(ExecutionQueueStatuses.Paused, unrelated.Status);
        Assert.Equal("La consulta terminó con su evidencia original.", secondTask.ResultSummary);
        if (!canGrant)
        {
            Assert.True(AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(grant.ResultJson));
            using var result = JsonDocument.Parse(grant.ResultJson);
            var failed = Assert.Single(result.RootElement.GetProperty("failedSynchronizations").EnumerateArray());
            Assert.Equal(secondTask.PublicId, failed.GetProperty("taskId").GetGuid());
            Assert.Equal(finalState, failed.GetProperty("status").GetString());
            Assert.Equal(secondTask.ErrorMessage, failed.GetProperty("message").GetString());
            Assert.Equal(secondTask.PublicId, Assert.Single(result.RootElement
                .GetProperty("synchronizationTaskIds").EnumerateArray()).GetGuid());
            Assert.Null(await queue.ClaimNextAsync("escritura", TimeSpan.FromMinutes(10)));
        }
    }

    [Theory]
    [InlineData("NotFound")]
    [InlineData("TechnicalError")]
    [InlineData("Conflict")]
    [InlineData("Recreated")]
    public async Task ExplicitPhysicalSynchronizationWaitsForItsNewIdentityWithoutReactivatingHistory(string resolution)
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var sync = await AddRemediationJobAsync(db, "CONSULTA-NUEVA", 101, 201, 301,
            remediationType: "GovernedApplicationConnectorAccountRecipientSynchronization");
        var identity = await AddRemediationJobAsync(db, "IDENTIDAD-NUEVA", 101, 201, 301,
            remediationType: "GovernedAccountResolveOrLink");
        var historical = await AddRemediationJobAsync(db, "IDENTIDAD-ANTERIOR", 101, 201, 301,
            remediationType: "GovernedAccountResolveOrLink");
        historical.Status = ExecutionQueueStatuses.Failed;
        historical.ResultJson = "{\"failureCode\":\"EXTERNAL_IDENTITY_QUERY_FAILED\",\"externalMutationStarted\":false}";
        var historicalTask = await db.AccessRemediationTasks.SingleAsync(x => x.Id == historical.EntityId);
        historicalTask.Status = AccessRemediationStatuses.Failed;
        var origin = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = ExecutionQueueStatuses.Completed };
        db.Add(origin);
        db.AccountTechnicalConnections.Add(new AccountTechnicalConnection { Id = 301, AccountId = 101,
            TechnicalConnectionId = 201, ResolutionStatus = resolution, LastOperationStatus = "IdentityResolutionBlocked" });
        await db.SaveChangesAsync();
        foreach (var task in await db.AccessRemediationTasks.Where(x => x.Id != historicalTask.Id).ToListAsync())
        {
            task.PersonId = 501;
            db.Add(new AccessRemediationTaskOrigin { AccessRemediationTaskId = task.Id, ExecutionQueueItemId = origin.Id });
        }
        sync.PriorityWeight = 1;
        sync.RequestSource = "SATAxis.SincronizacionExplicita";
        identity.PriorityWeight = 50;
        await db.SaveChangesAsync();
        var queue = new ExecutionQueueService(db);
        Assert.Equal(identity.PublicId, (await queue.ClaimNextAsync("identidad", TimeSpan.FromMinutes(10)))!.PublicId);
        Assert.Equal(0, sync.Attempts);
        await queue.CompleteOwnedByInternalIdAsync(identity.Id, "identidad", new CompleteExecutionQueueItemRequest(true));
        Assert.Equal(sync.PublicId, (await queue.ClaimNextAsync("consulta", TimeSpan.FromMinutes(10)))!.PublicId);
        Assert.Equal(ExecutionQueueStatuses.Failed, historical.Status);
        Assert.Equal(AccessRemediationStatuses.Failed, historicalTask.Status);
        Assert.Equal(0, historical.Attempts);
    }
}
