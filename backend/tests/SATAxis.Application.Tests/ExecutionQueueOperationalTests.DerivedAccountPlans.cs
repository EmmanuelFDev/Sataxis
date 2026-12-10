using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueOperationalTests
{
    [Fact]
    public async Task AccountPlanParentDoesNotBypassItsUnapprovedPredecessor()
    {
        await using var db = CreateDatabase();
        AddQueueSettings(db);
        var origin = new ExecutionQueueItem { JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = 12, Status = ExecutionQueueStatuses.Completed };
        db.Add(origin); await db.SaveChangesAsync();
        var notes = new ExecutionQueueItem { JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            EntityType = nameof(Person), EntityId = 100, OperationType = ExecutionOperationTypes.UpdateAttributes,
            Status = ExecutionQueueStatuses.Paused, PayloadJson = "{\"notes\":\"Propuesta sin aprobar\"}" };
        await ExecutionQueueModelRegistration.RegisterNewAsync(db, notes, [100], null, "{}", default);
        var plan = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(Person), EntityId = 100, OperationType = ExecutionOperationTypes.UpdateConnectors,
            Status = ExecutionQueueStatuses.Queued, ParentExecutionQueueItemId = origin.Id,
            AvailableAt = DateTimeOffset.UtcNow.AddSeconds(-1),
            PayloadJson = AccountPlanPayload() };
        await ExecutionQueueModelRegistration.RegisterNewAsync(db, plan, [100], null, "{}", default);

        Assert.Equal(notes.Id, plan.PredecessorExecutionQueueItemId);
        Assert.Null(await new ExecutionQueueService(db).ClaimNextAsync("conservar-orden", TimeSpan.FromMinutes(10)));
        var waiting = await db.ExecutionQueueItems.SingleAsync(item => item.Id == plan.Id);
        Assert.Equal(origin.Id, waiting.ParentExecutionQueueItemId);
        Assert.Equal(ExecutionQueueWaitingReasonCodes.PredecessorPending, waiting.WaitingReasonCode);
        Assert.Equal(0, waiting.Attempts);
        Assert.Equal(ExecutionQueueStatuses.Paused, notes.Status);
    }

    [Fact]
    public async Task IdenticalContentFromDifferentOriginsDoesNotLoseItsParent()
    {
        await using var db = CreateDatabase();
        var firstOrigin = new ExecutionQueueItem { Status = ExecutionQueueStatuses.Completed };
        var secondOrigin = new ExecutionQueueItem { Status = ExecutionQueueStatuses.Completed };
        db.AddRange(firstOrigin, secondOrigin); await db.SaveChangesAsync();
        ExecutionQueueItem Plan(long parentId) => new() { EntityType = nameof(Person), EntityId = 100,
            JobType = ExecutionQueueTypes.AccessModelReconciliation, OperationType = ExecutionOperationTypes.UpdateConnectors,
            Status = ExecutionQueueStatuses.Paused, ParentExecutionQueueItemId = parentId,
            PayloadJson = AccountPlanPayload() };
        var first = await ExecutionQueueModelRegistration.RegisterNewAsync(db, Plan(firstOrigin.Id), [100], null, "{}", default);
        var second = await ExecutionQueueModelRegistration.RegisterNewAsync(db, Plan(secondOrigin.Id), [100], null, "{}", default);
        var repeated = await ExecutionQueueModelRegistration.RegisterNewAsync(db, Plan(secondOrigin.Id), [100], null, "{}", default);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(second.Id, repeated.Id);
        Assert.Equal(secondOrigin.Id, repeated.ParentExecutionQueueItemId);
        Assert.Equal(first.Id, second.PredecessorExecutionQueueItemId);
    }

    private static string AccountPlanPayload() => JsonSerializer.Serialize(new
    {
        operationVariant = "AccountCreationPlan", governanceEntityType = nameof(Account),
        afterJson = JsonSerializer.Serialize(new { PersonInternalId = 100 })
    });
}
