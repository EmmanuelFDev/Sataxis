using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task OrganizationalPendingStatesFollowTechnicalDescendantsAndIgnoreCancelledHistorySql()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var clock = new MovementClock(DateTimeOffset.UtcNow);
        await using var db = fixture.CreateContext();
        var source = await db.PersonOrganizationalAssignments.SingleAsync();
        var start = clock.Now.AddHours(1);
        var end = start.AddHours(3);
        Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, clock).MoveAsync(source.PublicId,
            new(seed.Target, start, true, end, Convert.ToBase64String(source.RowVersion), "Prueba de estados de acceso"))).Status);
        var parentId = await RunningAsync(db, ExecutionOperationTypes.Move);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, clock).ApplyMovementByInternalIdAsync(source.Id, parentId)).Status);
        (await db.ExecutionQueueItems.SingleAsync(x => x.Id == parentId)).Status = ExecutionQueueStatuses.Completed;
        var outbound = await db.ExecutionQueueItems.SingleAsync(x => x.ParentExecutionQueueItemId == parentId && x.AvailableAt == start);
        var returning = await db.ExecutionQueueItems.SingleAsync(x => x.ParentExecutionQueueItemId == parentId && x.AvailableAt == end);
        outbound.Status = ExecutionQueueStatuses.Completed;
        var personWork = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            ParentExecutionQueueItemId = outbound.Id, Status = ExecutionQueueStatuses.Completed };
        db.Add(personWork);
        await db.SaveChangesAsync();
        var permissionWork = new ExecutionQueueItem { JobType = ExecutionQueueTypes.GrantPermission,
            ParentExecutionQueueItemId = personWork.Id, Status = ExecutionQueueStatuses.Running };
        // Una preparación posterior finalizada no puede ocultar los accesos de un movimiento anterior.
        db.AddRange(permissionWork, new ExecutionQueueItem { EntityType = nameof(PersonOrganizationalAssignment),
            EntityId = source.Id, JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, Status = ExecutionQueueStatuses.Completed });
        await db.SaveChangesAsync();
        var ids = new Dictionary<long, Guid> { [source.Id] = source.PublicId };
        var states = await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(PersonOrganizationalAssignment), ids);
        var summary = Assert.Single(states[source.Id]);
        Assert.Equal("OrganizationalAccessRunning", summary.PresentationState);
        Assert.Equal(2, summary.ChildSummary.Active);
        permissionWork.Status = ExecutionQueueStatuses.Failed;
        await db.SaveChangesAsync();
        states = await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(PersonOrganizationalAssignment), ids);
        Assert.Equal("OrganizationalAccessFailed", Assert.Single(states[source.Id]).PresentationState);
        Assert.Equal(1, Assert.Single(states[source.Id]).ChildSummary.Failed);
        permissionWork.Status = ExecutionQueueStatuses.Completed;
        await db.SaveChangesAsync();
        states = await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(PersonOrganizationalAssignment), ids);
        Assert.Equal("OrganizationalAccessScheduled", Assert.Single(states[source.Id]).PresentationState);
        clock.Now = end.AddTicks(-1);
        Assert.False(Assert.Single(await Service(db, clock).GetMovementsAsync(seed.Person)).HasReturned);
        clock.Now = end;
        var movement = Assert.Single(await Service(db, clock).GetMovementsAsync(seed.Person));
        Assert.True(movement.HasReturned);
        Assert.Null(movement.CompensatedAt); // Retorno automático, no retorno manual.
        returning.Status = ExecutionQueueStatuses.Cancelled;
        await db.SaveChangesAsync();
        Assert.Empty(await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(PersonOrganizationalAssignment), ids));
        permissionWork.Status = ExecutionQueueStatuses.Failed;
        await db.SaveChangesAsync();
        Assert.Empty(await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(PersonOrganizationalAssignment), ids));
        var response = await new PersonWorkspaceQueryService(db, null!).GetOrganizationalAssignmentDetailsAsync(seed.Person);
        var sourceDetail = Assert.IsAssignableFrom<IReadOnlyList<PersonOrganizationalAssignmentDetailItem>>(response.Value)
            .Single(row => row.Id == source.PublicId);
        Assert.Empty(sourceDetail.GovernedOperations);
        var history = Assert.IsType<GovernedOperationHistoryPage>((await new PersonWorkspaceQueryService(db, null!)
            .GetOrganizationalAssignmentHistoryAsync(seed.Person, source.PublicId, new())).Value);
        Assert.Equal(1, history.Items.Single(row => row.TaskId == summary.TaskId).ChildSummary.Failed);
        Assert.Equal(ExecutionQueueStatuses.Failed, (await db.ExecutionQueueItems.SingleAsync(row => row.Id == permissionWork.Id)).Status);
    }
}
