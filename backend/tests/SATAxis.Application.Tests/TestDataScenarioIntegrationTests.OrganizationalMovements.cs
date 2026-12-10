using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    private static async Task AddOrganizationalMovementHistoryForRemovalAsync(TestFixture fixture)
    {
        var source = await fixture.Db.PersonOrganizationalAssignments.OrderBy(x => x.Id).FirstAsync();
        var from = DateTimeOffset.UtcNow.AddHours(-2);
        source.ValidTo = from;
        var target = new PersonOrganizationalAssignment
        {
            PersonId = source.PersonId, OrganizationUnitPositionId = source.OrganizationUnitPositionId,
            IsPrimary = true, ValidFrom = from, ValidTo = from.AddHours(1), AssignmentSource = "Manual"
        };
        var returning = new PersonOrganizationalAssignment
        {
            PersonId = source.PersonId, OrganizationUnitPositionId = source.OrganizationUnitPositionId,
            IsPrimary = true, ValidFrom = from.AddHours(1), ContinuationOfAssignmentId = source.Id,
            AssignmentSource = "Manual"
        };
        var preparation = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, Status = ExecutionQueueStatuses.Completed,
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = source.Id,
            OperationType = ExecutionOperationTypes.UpdateAttributes
        };
        fixture.Db.AddRange(target, returning, preparation);
        await fixture.Db.SaveChangesAsync();
        fixture.Db.PersonOrganizationalMovements.Add(new PersonOrganizationalMovement
        {
            PersonId = source.PersonId, SourceAssignmentId = source.Id, TargetAssignmentId = target.Id,
            ReturnAssignmentId = returning.Id, PreparationQueueItemId = preparation.Id,
            RequestedStartAt = from, RequestedReturnAt = from.AddHours(1), Reason = "Historial temporal del escenario SQL"
        });
        await fixture.Db.SaveChangesAsync();
        fixture.Db.ChangeTracker.Clear();
        Assert.Single(await fixture.Db.PersonOrganizationalMovements.ToArrayAsync());
    }
}
