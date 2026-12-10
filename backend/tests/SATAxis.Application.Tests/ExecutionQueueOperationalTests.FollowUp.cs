using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueOperationalTests
{
    [Theory]
    [InlineData("exact", true)]
    [InlineData("other-person", false)]
    [InlineData("other-account", false)]
    [InlineData("other-application", false)]
    [InlineData("other-connector", false)]
    [InlineData("retired", false)]
    [InlineData("deleted", false)]
    [InlineData("captured", false)]
    public async Task HistoricalUnlinkedQueryRequiresAFreshRequestOnlyWhenItsExactRecipientNowExists(string scenario, bool blocked)
    {
        await using var db = CreateDatabase();
        db.AddRange(new BusinessApplication { Id = 401, Code = "CONSULTA", Name = "Aplicación de consulta" },
            new Connector { Id = 201, TechnicalConnectionId = 801, Code = "CONSULTA", Name = "Conector de consulta" },
            new Person { Id = 501, EmployeeNumber = "CONSULTA", FirstName = "Persona", LastName = "Consulta" });
        await db.SaveChangesAsync();
        var job = await AddRemediationJobAsync(db, "CONSULTA-DESTINO-ANTERIOR", 101, 201, 301, businessApplicationId: 401);
        var task = await db.AccessRemediationTasks.SingleAsync(row => row.Id == job.EntityId);
        task.PersonId = 501;
        task.Status = AccessRemediationStatuses.Failed;
        task.ResultSummary = job.ResultJson = "{\"externalMutationStarted\":false}";
        job.Status = ExecutionQueueStatuses.Failed;
        var recipient = new ApplicationConnectorAccountRecipient { Id = 601, PersonId = scenario == "other-person" ? 502 : 501,
            AccountTechnicalConnectionId = 301, BusinessApplicationConnectorId = 701,
            Status = scenario == "retired" ? "Inactive" : "Active", IsDeleted = scenario == "deleted" };
        db.AddRange(recipient,
            new AccountTechnicalConnection { Id = 301, TechnicalConnectionId = 801, AccountId = scenario == "other-account" ? 102 : 101, ConnectorId = 201 },
            new BusinessApplicationConnector { Id = 701, BusinessApplicationId = scenario == "other-application" ? 402 : 401,
                ConnectorId = scenario == "other-connector" ? 202 : 201 });
        if (scenario == "captured") task.ApplicationConnectorAccountRecipientId = recipient.Id;
        await db.SaveChangesAsync();
        var reasons = await AccessSynchronizationDependencyQuery.ChangedQueryDestinationsAsync(db, [task.Id], default);
        Assert.Equal(blocked, reasons.ContainsKey(task.Id));
        if (!blocked) return;

        var actor = new SysUser { Username = "consulta-historica" };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator };
        db.AddInitialRoleGrants(role);
        db.AddRange(actor, role); await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = actor.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        var current = new TaskReferenceActor(actor);
        var queue = new ExecutionQueueService(db, current, PartialUpdateSqlFixture.Audit(db));
        var tasks = new AccessRemediationTaskService(db, PartialUpdateSqlFixture.Audit(db), null!, current, queue);
        var row = (await queue.GetByInternalIdAsync(job.Id))!;
        Assert.False(row.ActionCapabilities!.CanRetry.Allowed);
        Assert.Equal(AccessSynchronizationDependencyQuery.ChangedQueryDestination, row.ActionCapabilities.CanRetry.BlockReason);
        Assert.Equal(AccessSynchronizationDependencyQuery.ChangedQueryDestination, (await tasks.GetOperationalAsync(task.PublicId))!.QueueBlockReason);
        var count = await db.ExecutionQueueItems.CountAsync();
        var workerError = await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RetryByInternalIdAsync(job.Id));
        Assert.Equal(AccessSynchronizationDependencyQuery.ChangedQueryDestination, workerError.Message);
        var taskError = await Assert.ThrowsAsync<InvalidOperationException>(() => tasks.QueueAsync(task.PublicId, new("Consulta de destino anterior")));
        Assert.Equal(AccessSynchronizationDependencyQuery.ChangedQueryDestination, taskError.Message);
        Assert.Equal(count, await db.ExecutionQueueItems.CountAsync());
    }

    [Theory]
    [InlineData("{}", 0, false, false)]
    [InlineData("{}", 1, true, true)]
    [InlineData("{\"externalMutationStarted\":false}", 1, false, false)]
    [InlineData("{\"externalMutationStarted\":true}", 1, true, true)]
    [InlineData("{\"externalMutationStarted\":false,\"currentFailure\":{\"externalMutationStarted\":true}}", 1, true, true)]
    [InlineData("{\"externalMutationStarted\":true,\"retryEvidence\":{\"version\":1,\"transientFailure\":false,\"externalMutationStarted\":true,\"externalEffectPossible\":false,\"transactionRolledBack\":true}}", 1, true, false)]
    public void PreDispatchFailureNeverForgetsEarlierExternalEffects(string previous, int attempts, bool started, bool possible)
    {
        var evidence = AccessRetryEvidence.BeforeDispatch((attempts, previous), (0, "{}"));
        Assert.Equal(started, evidence.ExternalMutationStarted);
        Assert.Equal(possible, evidence.ExternalEffectPossible);
        Assert.False(evidence.TransientFailure);
    }

    [Fact]
    public async Task RetryAndClaimUseTheSameSynchronizationPrerequisitesAndKeepFreshScopesSeparate()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var grant = await AddRemediationJobAsync(db, "ESCRITURA-BLOQUEADA", 101, 201, 301, technicalPermissionId: 401);
        var query = await AddRemediationJobAsync(db, "CONSULTA-BLOQUEANTE", 101, 201, 301,
            remediationType: "GovernedApplicationConnectorAccountRecipientSynchronization");
        var origin = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            Status = ExecutionQueueStatuses.Completed, EntityType = nameof(Person), EntityId = 501,
            RequestSource = ApplicationConnectorAccountRecipientAccessService.ExplicitSynchronizationSource };
        db.Add(origin); await db.SaveChangesAsync();
        foreach (var task in await db.AccessRemediationTasks.ToArrayAsync())
        {
            task.PersonId = 501;
            db.Add(new AccessRemediationTaskOrigin { AccessRemediationTaskId = task.Id, ExecutionQueueItemId = origin.Id });
        }
        query.Status = ExecutionQueueStatuses.Failed;
        var consultation = await db.AccessRemediationTasks.SingleAsync(task => task.Id == query.EntityId);
        consultation.Status = AccessRemediationStatuses.Failed;
        consultation.ErrorMessage = "Falta resolver el destino.";
        grant.ParentExecutionQueueItemId = origin.Id;
        await db.SaveChangesAsync();
        Assert.Null(await new ExecutionQueueService(db).ClaimNextAsync("barrera", TimeSpan.FromMinutes(1)));
        Assert.Equal(0, grant.Attempts);
        Assert.True(AccessRemediationExecutionPolicy.HasConfirmedNoExternalEffects(grant.ResultJson));
        var dependencies = await AccessSynchronizationDependencyQuery.ForTasksAsync(db, [grant.EntityId!.Value], default);
        var prerequisites = AccessSynchronizationDependencyQuery.ForExecution(dependencies[grant.EntityId.Value], origin.Id);
        Assert.NotNull(AccessSynchronizationDependencyQuery.RetryBlockReason(prerequisites));
        Assert.Equal(consultation.PublicId, Assert.Single(AccessSynchronizationDependencyQuery.ToPublic(prerequisites)).TaskId);
        consultation.Status = AccessRemediationStatuses.Verified;
        await db.SaveChangesAsync();
        dependencies = await AccessSynchronizationDependencyQuery.ForTasksAsync(db, [grant.EntityId.Value], default);
        Assert.Null(AccessSynchronizationDependencyQuery.RetryBlockReason(dependencies[grant.EntityId.Value]));
    }

    [Fact]
    public void MissingRecipientSnapshotRequiresANewSynchronizationInsteadOfAnIdenticalReplay()
    {
        var result = JsonSerializer.Serialize(new { failureCode = AccessRemediationFailureCodes.AccountRecipientRequired,
            externalMutationStarted = false, retryEvidence = new AccessRetryEvidence(1, false, false, false, null) });
        Assert.NotNull(AccessRemediationExecutionPolicy.GetTaskRetryBlockReason(AccessRemediationStatuses.Failed, result, false));
        Assert.Null(AccessRemediationExecutionPolicy.GetTaskRetryBlockReason(AccessRemediationStatuses.Approved, result, false));
    }

    [Fact]
    public async Task DetachedRetriesRequireAnUnambiguousOriginAndNeverJoinAnotherRequestForTheSamePerson()
    {
        await using var db = CreateDatabase();
        var initial = await AddRemediationJobAsync(db, "CONSULTA-CON-ORIGEN", 101, 201, 301,
            remediationType: "GovernedApplicationConnectorAccountRecipientSynchronization");
        var root = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = ExecutionQueueStatuses.Completed };
        var unrelated = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = ExecutionQueueStatuses.Completed };
        var retry = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = initial.EntityId, Status = ExecutionQueueStatuses.Failed };
        db.AddRange(root, unrelated, retry); await db.SaveChangesAsync();
        initial.ParentExecutionQueueItemId = root.Id;
        db.Add(new AccessRemediationTaskOrigin { AccessRemediationTaskId = initial.EntityId!.Value, ExecutionQueueItemId = root.Id });
        await db.SaveChangesAsync();
        Assert.Equal(retry.Id, Assert.Single(await ExecutionQueueFollowUpScopeQuery.DetachedRetriesAsync(db, [root.Id, initial.Id], default)).Item.Id);
        Assert.Empty(await ExecutionQueueFollowUpScopeQuery.DetachedRetriesAsync(db, [unrelated.Id], default));
        db.Add(new AccessRemediationTaskOrigin { AccessRemediationTaskId = initial.EntityId.Value, ExecutionQueueItemId = unrelated.Id });
        await db.SaveChangesAsync();
        Assert.Empty(await ExecutionQueueFollowUpScopeQuery.DetachedRetriesAsync(db, [root.Id, initial.Id], default));
    }
}
