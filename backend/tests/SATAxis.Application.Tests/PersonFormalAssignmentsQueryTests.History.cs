using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class PersonFormalAssignmentsQueryTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task MovementHistoryPagesGlobalPriorityAndKeepsSourceScopeAndActiveTotals()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup);
        var source = seed.OrganizationalAssignment;
        var target = new PersonOrganizationalAssignment { PersonId = seed.Person.Id,
            OrganizationUnitPositionId = source.OrganizationUnitPositionId, ValidFrom = DateTimeOffset.UtcNow };
        var returning = new PersonOrganizationalAssignment { PersonId = seed.Person.Id,
            OrganizationUnitPositionId = source.OrganizationUnitPositionId, ValidFrom = DateTimeOffset.UtcNow.AddDays(1) };
        setup.AddRange(target, returning); await setup.SaveChangesAsync();
        ExecutionQueueItem Task(long id, string status) => new() { EntityId = id,
            EntityType = ModelActionExecutionPolicies.PersonOrganizationalAssignmentEntityType,
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, OperationType = ExecutionOperationTypes.UpdateAttributes,
            QueueName = "prueba-sin-worker", Status = status, PayloadJson = "{}" };
        var prep = Task(source.Id, ExecutionQueueStatuses.Completed);
        var unrelatedSource = Task(source.Id, ExecutionQueueStatuses.Failed);
        var roots = Enumerable.Range(0, 131).Select(index => Task(target.Id,
            index == 0 ? ExecutionQueueStatuses.Failed : index == 1 ? ExecutionQueueStatuses.Queued : ExecutionQueueStatuses.Completed)).ToArray();
        var returnWork = Task(returning.Id, ExecutionQueueStatuses.Completed);
        setup.AddRange(roots); setup.AddRange(prep, unrelatedSource, returnWork); await setup.SaveChangesAsync();
        var movement = new PersonOrganizationalMovement { PersonId = seed.Person.Id, SourceAssignmentId = source.Id,
            TargetAssignmentId = target.Id, ReturnAssignmentId = returning.Id, PreparationQueueItemId = prep.Id,
            RequestedStartAt = DateTimeOffset.UtcNow, Reason = "Historia paginada" };
        setup.Add(movement); await setup.SaveChangesAsync();
        await using var db = fixture.CreateContext(); var service = new PersonWorkspaceQueryService(db, null!);
        var ids = new Dictionary<long, Guid> { [source.Id] = source.PublicId, [target.Id] = target.PublicId, [returning.Id] = returning.PublicId };
        var old = await GovernedOperationSummaryQuery.HistoryByEntityAsync(db,
            ModelActionExecutionPolicies.PersonOrganizationalAssignmentEntityType, ids);
        var expected = ids.Keys.SelectMany(id => (old.GetValueOrDefault(id) ?? [])
            .OrderBy(value => GovernedOperationSummaryFactory.ShouldExpose(value) ? 0 : 1))
            .Where(value => value.TaskId == prep.PublicId || value.EntityId == target.PublicId || value.EntityId == returning.PublicId)
            .OrderByDescending(value => value.ChildSummary.Failed > 0 || value.Status == "Failed" ? 2 : value.BlocksEntityOperations ? 1 : 0)
            .DistinctBy(value => value.TaskId).ToArray();
        await setup.ExecutionQueueItems.Where(item => item.Id == unrelatedSource.Id)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.PayloadJson, new string('x', 6_100_000)));
        await db.Database.OpenConnectionAsync();
        var connection = (SqlConnection)db.Database.GetDbConnection();
        connection.StatisticsEnabled = true; connection.ResetStatistics();
        var first = Assert.IsType<GovernedOperationHistoryPage>((await service.GetOrganizationalMovementHistoryAsync(
            seed.Person.PublicId, movement.PublicId, new(PageSize: 100))).Value);
        Assert.Equal(133, first.Total); Assert.Equal(100, first.Items.Count); Assert.True(first.HasActiveWork);
        Assert.Equal(roots[0].PublicId, first.Representative!.TaskId);
        Assert.Equal(JsonSerializer.Serialize(expected.Take(100)), JsonSerializer.Serialize(first.Items));
        Assert.DoesNotContain(first.Items, item => item.TaskId == unrelatedSource.PublicId);
        var last = Assert.IsType<GovernedOperationHistoryPage>((await service.GetOrganizationalMovementHistoryAsync(
            seed.Person.PublicId, movement.PublicId, new(Page: 99, PageSize: 100))).Value);
        Assert.Equal(2, last.Page); Assert.Equal(33, last.Items.Count); Assert.True(last.HasActiveWork);
        Assert.Equal(first.Representative.TaskId, last.Representative!.TaskId);
        Assert.Equal(JsonSerializer.Serialize(expected.Skip(100)), JsonSerializer.Serialize(last.Items));
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 4_000_000,
            "El historial del movimiento no debe descargar el cuerpo ancho de otra operación del origen.");
        Assert.Null((await service.GetOrganizationalMovementHistoryAsync(Guid.NewGuid(), movement.PublicId, new())).Value);
        Assert.Null((await service.GetOrganizationalAssignmentHistoryAsync(seed.Person.PublicId, Guid.NewGuid(), new())).Value);
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetOrganizationalMovementHistoryAsync(
            seed.Person.PublicId, movement.PublicId, new(), cancellation.Token));
        Assert.Empty(db.ChangeTracker.Entries());
    }
}
