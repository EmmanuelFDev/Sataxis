using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class AssignmentPlanTaskCancellationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CancellingAPlanRetainsSharedWorkAndOnlyItsOtherAuthorizedScope()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        long ownedId, sharedId, otherId, cancelledCauseId, personId;
        await using (var db = fixture.CreateContext())
        {
            var person = new Person { EmployeeNumber = "SHARED-PLAN", FirstName = "Persona", LastName = "Prueba" };
            db.Add(person);
            await db.SaveChangesAsync();
            personId = person.Id;
            var permissions = await TemporalAssignmentSqlCatalog.AddPermissionsAsync(db, 2);
            var cause = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
                EntityType = nameof(Person), EntityId = person.Id, Status = ExecutionQueueStatuses.Completed };
            var other = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
                EntityType = nameof(Person), EntityId = person.Id, Status = ExecutionQueueStatuses.Queued };
            cause.ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(Person), person.Id,
                new Dictionary<long, PolicyAccessReconciliationScope> { [person.Id] = new([], [], [permissions[0].Id]) }).Write(null);
            other.ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(Person), person.Id,
                new Dictionary<long, PolicyAccessReconciliationScope> { [person.Id] = new([], [], [permissions[1].Id]) }).Write(null);
            db.AddRange(cause, other);
            await db.SaveChangesAsync();
            cancelledCauseId = cause.Id;
            otherId = other.Id;
            var owned = new AccessRemediationTask { TaskNumber = "OWNED", PersonId = person.Id, Status = AccessRemediationStatuses.PendingExecution };
            var shared = new AccessRemediationTask { TaskNumber = "SHARED", PersonId = person.Id, Status = AccessRemediationStatuses.PendingExecution };
            db.AddRange(owned, shared);
            await db.SaveChangesAsync();
            ownedId = owned.Id;
            sharedId = shared.Id;
            db.AccessRemediationTaskOrigins.AddRange(
                new() { ExecutionQueueItemId = cause.Id, AccessRemediationTaskId = owned.Id },
                new() { ExecutionQueueItemId = cause.Id, AccessRemediationTaskId = shared.Id },
                new() { ExecutionQueueItemId = other.Id, AccessRemediationTaskId = shared.Id });
            db.ExecutionQueueItems.AddRange(
                new() { EntityType = nameof(AccessRemediationTask), EntityId = owned.Id,
                    ParentExecutionQueueItemId = cause.Id, Status = ExecutionQueueStatuses.Queued },
                new() { EntityType = nameof(AccessRemediationTask), EntityId = shared.Id,
                    ParentExecutionQueueItemId = cause.Id, Status = ExecutionQueueStatuses.Queued });
            await db.SaveChangesAsync();
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                await AssignmentPlanTaskCancellation.CancelAsync(db, [cause], DateTimeOffset.UtcNow, default);
                await transaction.CommitAsync();
            });
        }
        await using var verification = fixture.CreateContext();
        Assert.Equal(AccessRemediationStatuses.Cancelled, (await verification.AccessRemediationTasks.SingleAsync(x => x.Id == ownedId)).Status);
        var remaining = await verification.AccessRemediationTasks.SingleAsync(x => x.Id == sharedId);
        Assert.Equal(AccessRemediationStatuses.PendingExecution, remaining.Status);
        Assert.Equal(ExecutionQueueStatuses.Queued, (await verification.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == sharedId)).Status);
        Assert.Equal(ExecutionQueueStatuses.Queued, (await verification.ExecutionQueueItems.SingleAsync(x => x.Id == otherId)).Status);
        Assert.Single(await verification.AccessRemediationTaskOrigins.ToArrayAsync());
        Assert.Equal(2, await verification.AccessRemediationTaskOrigins.IgnoreQueryFilters().CountAsync(x => x.ExecutionQueueItemId == cancelledCauseId && x.IsDeleted));
        var scope = await new PolicyAccessReconciliationExecutionScopeService(verification).ReadTaskScopeAsync(remaining, personId, default);
        var otherScope = PolicyAccessReconciliationCheckpoint.Read((await verification.ExecutionQueueItems.SingleAsync(x => x.Id == otherId)).ResultJson)!;
        Assert.Equal(otherScope.PersonScopes[personId].TechnicalPermissionIds, scope!.TechnicalPermissionIds);
    }
}
