using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TemporaryPrimaryMovementSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TemporaryMovementPreservesExactPeriodsAndCancellationRestoresUnstartedTimeline()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var from = DateTimeOffset.UtcNow.AddDays(2).ToOffset(TimeSpan.FromHours(-3));
        var to = from.AddHours(7).AddSeconds(19);
        var reason = new string('M', 4000);
        long queueId;
        await using (var db = fixture.CreateContext())
        {
            var source = await db.PersonOrganizationalAssignments.SingleAsync();
            Assert.Equal(UseCaseHttpStatus.BadRequest, (await Service(db).MoveAsync(source.PublicId,
                new(seed.Target, from, true, to, Convert.ToBase64String(source.RowVersion), new string('M', 4001)))).Status);
            var person = await db.Persons.SingleAsync(x => x.PublicId == seed.Person);
            var sourcePair = await db.OrganizationUnitPositions.SingleAsync(x => x.Id == source.OrganizationUnitPositionId);
            var targetPair = await db.OrganizationUnitPositions.SingleAsync(x => x.PublicId == seed.Target);
            var labor = new LaborRole { Code = "MOV-EXCL", Name = "Rol excluible" };
            db.Add(labor);
            await db.SaveChangesAsync();
            db.AddRange(new PositionLaborRole { PositionId = sourcePair.PositionId, LaborRoleId = labor.Id },
                new PositionLaborRole { PositionId = targetPair.PositionId, LaborRoleId = labor.Id });
            var prior = ExclusionKey.Of(person.Id, sourcePair).New();
            prior.LaborRoleId = labor.Id;
            prior.Reason = "Exclusión previa en el puesto de origen";
            db.Add(prior);
            await db.SaveChangesAsync();

            var exclusions = new PersonAccessExclusionService(db, PartialUpdateSqlFixture.Audit(db));
            var preview = await exclusions.PreviewAsync(new(person.PublicId, "Position",
                OrganizationUnitPositionId: targetPair.PublicId, ValidFrom: from, ValidTo: to), default);
            Assert.True(preview.Scheduled);
            Assert.False(Assert.Single(preview.Options).Selected);
            var selection = new AccessExclusionSelection([new("LaborRole", labor.PublicId)], "Excluir sólo el rol del destino", preview.Version);
            var response = await Service(db).MoveAsync(source.PublicId, new(seed.Target, from, true, to,
                Convert.ToBase64String(source.RowVersion), reason, Exclusions: selection));
            Assert.True(response.Status == UseCaseHttpStatus.Created, System.Text.Json.JsonSerializer.Serialize(response.Value));
            Assert.Null((await db.PersonOrganizationalAssignments.AsNoTracking().SingleAsync()).ValidTo);
            queueId = await RunningAsync(db, ExecutionOperationTypes.Move);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db).ApplyMovementByInternalIdAsync(source.Id, queueId)).Status);
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db).ApplyMovementByInternalIdAsync(source.Id, queueId)).Status);
            var queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queueId);
            queue.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
        }
        Guid movementId;
        await using (var db = fixture.CreateContext())
        {
            var periods = await db.PersonOrganizationalAssignments.OrderBy(x => x.ValidFrom).ToArrayAsync();
            Assert.Equal(3, periods.Length);
            Assert.Equal(from, periods[0].ValidTo);
            Assert.Equal(from, periods[1].ValidFrom);
            Assert.Equal(to, periods[1].ValidTo);
            Assert.Equal(to, periods[2].ValidFrom);
            Assert.Null(periods[2].ValidTo);
            Assert.Equal(periods[0].Id, periods[2].ContinuationOfAssignmentId);
            Assert.Equal(periods[0].OrganizationUnitPositionId, periods[2].OrganizationUnitPositionId);
            var rules = await db.PersonAccessExclusions.AsNoTracking().ToArrayAsync();
            var prepared = Assert.Single(rules, x => x.PendingPositionAssignmentId == periods[1].Id);
            var prior = Assert.Single(rules, x => x.PendingPositionAssignmentId == null);
            Assert.Equal(prior.LaborRoleId, prepared.LaborRoleId);
            Assert.Equal(prior.Id, Assert.Single(await AccessExclusionRules.AtAsync(db, periods[0].PersonId, from.AddTicks(-1), default)).Id);
            Assert.Contains(await AccessExclusionRules.AtAsync(db, periods[0].PersonId, from, default), row => row.Id == prepared.Id);
            var returnPreview = await new PersonAccessExclusionService(db, PartialUpdateSqlFixture.Audit(db))
                .PreviewAsync(new(seed.Person, "Position", periods[2].PublicId), default);
            Assert.True(Assert.Single(returnPreview.Options).Selected);
            var transitions = await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == queueId).ToArrayAsync();
            Assert.Equal(2, transitions.Length);
            Assert.All(transitions, x => Assert.Equal(ExecutionQueueStatuses.Scheduled, x.Status));
            var summaries = await GovernedOperationSummaryQuery.LatestByEntityAsync(db,
                nameof(PersonOrganizationalAssignment), new Dictionary<long, Guid> { [periods[0].Id] = periods[0].PublicId });
            Assert.Equal("OrganizationalAccessScheduled", Assert.Single(summaries[periods[0].Id]).PresentationState);
            Assert.All(transitions, x =>
            {
                using var payload = System.Text.Json.JsonDocument.Parse(x.PayloadJson);
                Assert.Equal(reason, payload.RootElement.GetProperty("reason").GetString());
            });
            Assert.Contains(transitions, x => x.AvailableAt == from);
            Assert.Contains(transitions, x => x.AvailableAt == to);
            Assert.Equal(0, await new PersonOrganizationalAssignmentExpirationService(db).DiscoverDueAsync(to.AddHours(1)));
            var movement = await db.PersonOrganizationalMovements.SingleAsync();
            Assert.Equal(reason, movement.Reason);
            movementId = movement.PublicId;
            var cancel = new CancelOrganizationalPlanRequest(Convert.ToBase64String(movement.RowVersion), "Se canceló la planificación");
            var claimedTransition = Assert.Single(transitions, x => x.AvailableAt == from);
            claimedTransition.Status = ExecutionQueueStatuses.Running;
            claimedTransition.Attempts = 1;
            claimedTransition.StartedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Service(db).CancelMovementAsync(movementId, cancel));
            Assert.Null(movement.CancelledAt);
            Assert.Equal(2, await db.PersonAccessExclusions.CountAsync());

            var claimedId = claimedTransition.Id;
            claimedTransition = await db.ExecutionQueueItems.SingleAsync(x => x.Id == claimedId);
            claimedTransition.Status = ExecutionQueueStatuses.Scheduled;
            claimedTransition.Attempts = 0;
            claimedTransition.StartedAt = null;
            await db.SaveChangesAsync();
            var response = await Service(db).CancelMovementAsync(movementId, cancel);
            Assert.True(response.Status == UseCaseHttpStatus.Created, System.Text.Json.JsonSerializer.Serialize(response.Value));
            var cancellationId = await RunningAsync(db, ExecutionOperationTypes.UpdateAttributes);
            Assert.Equal(UseCaseHttpStatus.Ok,
                (await Service(db).ApplyPlanCancellationByInternalIdAsync(movement.TargetAssignmentId, cancellationId)).Status);
        }
        await using (var db = fixture.CreateContext())
        {
            var original = Assert.Single(await db.PersonOrganizationalAssignments.ToArrayAsync());
            Assert.Null(original.ValidTo);
            Assert.Null(original.ClosureReason);
            Assert.Null(Assert.Single(await db.PersonAccessExclusions.ToArrayAsync()).PendingPositionAssignmentId);
            var discarded = await db.PersonAccessExclusions.IgnoreQueryFilters().SingleAsync(x => x.IsDeleted);
            Assert.Null(discarded.PendingPositionAssignmentId);
            Assert.Equal(AccessExclusionRules.CancelReason, discarded.RemovalReason);
            Assert.Equal(3, await db.PersonOrganizationalAssignments.IgnoreQueryFilters().CountAsync());
            Assert.NotNull((await db.PersonOrganizationalMovements.SingleAsync(x => x.PublicId == movementId)).CancelledAt);
            Assert.All(await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == queueId).ToArrayAsync(),
                x => Assert.Equal(ExecutionQueueStatuses.Cancelled, x.Status));
            Assert.Empty(await GovernedOperationSummaryQuery.LatestByEntityAsync(db,
                nameof(PersonOrganizationalAssignment), new Dictionary<long, Guid> { [original.Id] = original.PublicId }));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MovementRejectsSecondaryAndStaleVersionWithoutChangingPeriods()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using var first = fixture.CreateContext();
        var source = await first.PersonOrganizationalAssignments.SingleAsync();
        var stale = Convert.ToBase64String(source.RowVersion);
        await using (var second = fixture.CreateContext())
        {
            var current = await second.PersonOrganizationalAssignments.SingleAsync();
            current.AssignmentSource = "Modificado en otra sesión";
            await second.SaveChangesAsync();
        }
        await using var fresh = fixture.CreateContext();
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Service(fresh).MoveAsync(source.PublicId,
            new(seed.Target, DateTimeOffset.UtcNow.AddDays(2), RowVersion: stale, Reason: "Movimiento de prueba")));
        fresh.ChangeTracker.Clear();
        source = await fresh.PersonOrganizationalAssignments.SingleAsync();
        source.IsPrimary = false;
        await fresh.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.BadRequest, (await Service(fresh).MoveAsync(source.PublicId,
            new(seed.Target, DateTimeOffset.UtcNow.AddDays(2), RowVersion: Convert.ToBase64String(source.RowVersion), Reason: "Movimiento de prueba"))).Status);
        Assert.Empty(await fresh.PersonOrganizationalMovements.ToArrayAsync());
        Assert.Null((await fresh.PersonOrganizationalAssignments.AsNoTracking().SingleAsync()).ValidTo);
    }

    private static PersonOrganizationalAssignmentLifecycleService Service(SataxisDbContext db, TimeProvider? clock = null) =>
        new(db, PartialUpdateSqlFixture.Audit(db), new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), clock);

    private static async Task<long> RunningAsync(SataxisDbContext db, string operation, string? entityType = null)
    {
        var queue = await db.ExecutionQueueItems.SingleAsync(x => (entityType == null
                ? x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle : x.EntityType == entityType)
            && x.OperationType == operation);
        var dispatch = await new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser())
            .ApplyNowAsync(new([queue.PublicId]));
        Assert.True(dispatch.Status == UseCaseHttpStatus.Ok, System.Text.Json.JsonSerializer.Serialize(dispatch.Value));
        var claimed = await new ExecutionQueueService(db).ClaimNextAsync("prueba-movimientos", TimeSpan.FromMinutes(5));
        Assert.True(claimed is not null, string.Join("; ", await db.ExecutionQueueItems.AsNoTracking()
            .Select(x => x.JobType + ": " + x.Status + " / " + x.WaitingReasonCode + " / " + x.ProgressMessage).ToArrayAsync()));
        Assert.Equal(queue.Id, claimed.Id);
        return queue.Id;
    }

    private static async Task<(Guid Person, Guid Target)> SeedAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        var person = new Person { EmployeeNumber = "MOV-01", FirstName = "Persona", LastName = "Movimiento" };
        var type = new OrganizationUnitType { Code = "MOV-TYPE", Name = "Unidad de prueba" };
        var a = new Position { Code = "MOV-A", Name = "Origen" };
        var b = new Position { Code = "MOV-B", Name = "Destino" };
        db.AddRange(person, type, a, b);
        await db.SaveChangesAsync();
        var unit = new OrganizationUnit { Code = "MOV-UNIT", Name = "Unidad", OrganizationUnitTypeId = type.Id };
        db.Add(unit);
        await db.SaveChangesAsync();
        var source = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = a.Id };
        var target = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = b.Id };
        db.AddRange(source, target);
        await db.SaveChangesAsync();
        db.Add(new PersonOrganizationalAssignment { PersonId = person.Id, OrganizationUnitPositionId = source.Id,
            IsPrimary = true, ValidFrom = DateTimeOffset.UtcNow.AddDays(-3), AssignmentSource = "Manual" });
        await db.SaveChangesAsync();
        return (person.PublicId, target.PublicId);
    }
}
