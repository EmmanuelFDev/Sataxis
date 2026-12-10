using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public async Task PositionStateWithoutPopulationEvent194KeepsOneAppliedResult(bool activating, bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup); var actors = await ActorsAsync(setup);
        seed.Position.Status = activating ? "Inactive" : "Active";
        await AssignedCatalogEvent194Sql.PoliciesAsync(setup, nameof(Position), governed);
        var actor = new Actor(actors.Requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        var actions = new AccessChangeTaskApplicationService(db, actor); var queue = new ExecutionQueueService(db, actor);
        var models = Models(db, actor); var current = (await models.GetAsync(seed.Position.PublicId))!;
        await models.SaveAsync(current.Id, PutPositionLaborRoleModelRequest.From(current).ToSaveRequest() with
            { Status = activating ? "Active" : "Inactive", Reason = "Cambio sin población" });
        var handler = new AccessImpactQueueJobHandler(new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!,
            AgileGovernedLifecycleRuntimeTests.RecipientAccessWithoutExternalEffects(), modelTasks: actions), new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!,
            executionQueue: queue, positionModels: models, sodActivationGuard: new SoDActivationGuard(db));
        await FinishBriefFormal194Async(db, fixture, queue, actions, handler);
        var final = Assert.Single(await db.NotificationOccurrences.ToArrayAsync());
        Assert.Equal(seed.Position.PublicId, final.ResourceId); Assert.Equal("ProcessResult", final.Kind); Assert.Equal("Success", final.Severity);
        Assert.Equal(actors.Requester.Id, Assert.Single(await db.UserNotifications.ToArrayAsync()).RecipientSysUserId);
        Assert.Equal(activating ? "Active" : "Inactive", (await db.Positions.SingleAsync(x => x.Id == seed.Position.Id)).Status);
        Assert.Empty(await db.PersonOrganizationalAssignments.ToArrayAsync()); Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task AssignedUnitMoveEvent194KeepsItsOneLocalFactAndTheExistingAccess(bool governed)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup); var actors = await ActorsAsync(setup);
        var graph = await AssignedCatalogEvent194Sql.SeedAccessAsync(setup, seed.People[0], seed.People[1]);
        await AssignAsync(setup, seed, 0);
        await AssignedCatalogEvent194Sql.PoliciesAsync(setup, nameof(OrganizationUnit), governed);
        var unit = await setup.OrganizationUnits.SingleAsync(x => x.Id == seed.Pairs[0].OrganizationUnitId);
        var parent = await setup.OrganizationUnits.SingleAsync(x => x.Id == seed.Pairs[1].OrganizationUnitId);
        var type = await setup.OrganizationUnitTypes.SingleAsync();
        var actor = new Actor(actors.Requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        var actions = new AccessChangeTaskApplicationService(db, actor); var queue = new ExecutionQueueService(db, actor);
        var units = new OrganizationTreeAdministrationService(db, null!, actions, PartialUpdateSqlFixture.Audit(db));
        var before = await new EffectiveAccessCalculationService(db).CalculateAsync(seed.People[0].Id, DateTimeOffset.UtcNow);
        Assert.True((int)(await units.UpdateAsync("unit", unit.PublicId, new(unit.Code, unit.Name, unit.Description, unit.Status,
            type.PublicId, parent.PublicId, null, null, unit.RowVersion, OperationReason: "Mover Unidad con Persona asignada"))).Status < 400);
        var handler = new AccessImpactQueueJobHandler(null!, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!,
            executionQueue: queue, organizationUnits: units, sodActivationGuard: new SoDActivationGuard(db));
        await FinishBriefFormal194Async(db, fixture, queue, actions, handler);
        var final = Assert.Single(await db.NotificationOccurrences.ToArrayAsync()); Assert.Equal("ProcessResult", final.Kind); Assert.Equal("Success", final.Severity);
        Assert.Equal(unit.PublicId, final.ResourceId); Assert.Equal(actors.Requester.Id, Assert.Single(await db.UserNotifications.ToArrayAsync()).RecipientSysUserId);
        Assert.Equal(parent.Id, (await db.OrganizationUnits.SingleAsync(x => x.Id == unit.Id)).ParentOrganizationUnitId);
        var after = await new EffectiveAccessCalculationService(db).CalculateAsync(seed.People[0].Id, DateTimeOffset.UtcNow);
        Assert.Equal(before!.Permissions.Where(x => x.Expected).Select(x => x.AccessId).Order(), after!.Permissions.Where(x => x.Expected).Select(x => x.AccessId).Order());
        Assert.Contains(after.Permissions, x => x.AccessId == graph.Shared.Id && x.Expected);
        Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync()); Assert.Single(await db.PersonOrganizationalAssignments.ToArrayAsync());
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public async Task AssignedPairRemovalEvent194RejectsCurrentAndFutureAssignmentsWithoutWork(bool governed, bool future)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var seed = await SeedAsync(setup); var actors = await ActorsAsync(setup);
        await AssignAsync(setup, seed, 0);
        if (future) (await setup.PersonOrganizationalAssignments.SingleAsync()).ValidFrom = DateTimeOffset.UtcNow.AddDays(2);
        await AssignedCatalogEvent194Sql.PoliciesAsync(setup, nameof(OrganizationUnit), governed);
        var actor = new Actor(actors.Requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        var actions = new AccessChangeTaskApplicationService(db, actor); var audit = PartialUpdateSqlFixture.Audit(db);
        var relationships = new FormalOrganizationRelationshipLifecycleService(db, audit, actions, new AccessImpactPopulationQuery(db), null!);
        var pairs = new OrganizationUnitPositionLifecycleService(db, audit, actions, relationships);
        var pair = await db.OrganizationUnitPositions.SingleAsync(x => x.Id == seed.Pairs[0].Id); var version = pair.RowVersion.ToArray();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await pairs.DeleteAsync(pair.PublicId, operationReason: "Retirar pareja ocupada" )).Status);
        await using var verify = fixture.CreateContext();
        Assert.Equal(version, (await verify.OrganizationUnitPositions.SingleAsync(x => x.Id == pair.Id)).RowVersion);
        Assert.Single(await verify.PersonOrganizationalAssignments.ToArrayAsync()); Assert.Empty(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await verify.AccessChangeEntitySnapshots.ToArrayAsync()); Assert.Empty(await verify.NotificationOccurrences.ToArrayAsync()); Assert.Empty(await verify.UserNotifications.ToArrayAsync());
    }

    private static async Task FinishBriefFormal194Async(SataxisDbContext db, PartialUpdateSqlFixture fixture, ExecutionQueueService queue,
        AccessChangeTaskApplicationService actions, AccessImpactQueueJobHandler handler)
    {
        var root = await db.ExecutionQueueItems.SingleOrDefaultAsync();
        if (root is not null)
        {
            Assert.Empty(await db.NotificationOccurrences.ToArrayAsync());
            if ((await actions.GetByIdAsync(root.PublicId))?.WorkerDispatch?.Status == WorkerDispatchStatuses.WaitingManual)
                Assert.Equal(UseCaseHttpStatus.Ok, (await actions.ApplyNowAsync(new([root.PublicId]))).Status);
            var work = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("formal-breve194", TimeSpan.FromMinutes(5)));
            var context = new ExecutionQueueJobContext(work, QueuePayload.Parse(work.PayloadJson), new FormalBriefRuntime194(fixture, work.Id));
            var result = await handler.HandleAsync(context, default); await handler.HandleAsync(context, default);
            db.ChangeTracker.Clear(); Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(work.Id, "formal-breve194", new(true, JsonSerializer.Serialize(result))));
            Assert.Equal(ExecutionQueueStatuses.Completed, (await db.ExecutionQueueItems.SingleAsync()).Status);
        }
    }

    private sealed class FormalBriefRuntime194(PartialUpdateSqlFixture fixture, long id) : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => default;
        public Task EnsureCanContinueAsync(CancellationToken ct) { ct.ThrowIfCancellationRequested(); return Task.CompletedTask; }
        public async Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken ct, string? checkpointToken = null)
        {
            await using var db = fixture.CreateContext();
            Assert.NotNull(await new ExecutionQueueService(db).UpdateOwnedProgressByInternalIdAsync(id, "formal-breve194", TimeSpan.FromMinutes(5), new(percent,current,total,message,checkpointToken),ct));
        }
    }
}
