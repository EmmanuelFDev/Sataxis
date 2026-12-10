using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UnitRollbackAndRestartBeforeFirstChildKeepTheAppliedPopulationAndOneNoticePerFact()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db);
        var actors = await ActorsAsync(db);
        var actor = new Actor(actors.Requester);
        await AssignAsync(db, seed, 0);
        await AssignAsync(db, seed, 1);
        db.Add(new SystemParameter { Key = "WorkerDispatch.AccessModelChange", Value = "AutomaticAfterApproval" });
        await db.SaveChangesAsync();

        OrganizationTreeAdministrationService Tree(SataxisDbContext session) =>
            new(session, null!, new AccessChangeTaskApplicationService(session, actor), PartialUpdateSqlFixture.Audit(session));

        var unit = await db.OrganizationUnits.SingleAsync(x => x.Id == seed.Pairs[0].OrganizationUnitId);
        await Tree(db).UpdateAsync("unit", unit.PublicId, await FormalUnitRequestAsync(db, seed, status: "Inactive"));
        var root = await db.ExecutionQueueItems.AsNoTracking().SingleAsync();
        var claim = await new ExecutionQueueService(db).ClaimNextAsync("worker-posicion", TimeSpan.FromMinutes(10));
        Assert.Equal(root.Id, claim!.Id);
        var originalVersion = (await db.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Id == unit.Id)).RowVersion;
        var originalNotices = await db.NotificationOccurrences.CountAsync();
        var originalAudits = await db.AuditLogs.CountAsync();
        var expected = seed.People.Take(2).Select(x => x.Id).Order().ToArray();

        // Fallo de la transacción exterior después de grabar modelo, alcance y avisos.
        await using (var interrupted = fixture.CreateContext())
        {
            await interrupted.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await interrupted.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                Assert.Equal(expected, await Tree(interrupted).ApplyModelByInternalTaskIdAsync(root.Id));
                Assert.NotNull((await interrupted.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).AppliedAt);
                await transaction.RollbackAsync();
            });
        }
        Assert.Equal(originalVersion, (await db.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Id == unit.Id)).RowVersion);
        Assert.Null((await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).AppliedAt);
        Assert.Equal(originalNotices, await db.NotificationOccurrences.CountAsync());
        Assert.Equal(originalAudits, await db.AuditLogs.CountAsync());

        // El proceso termina una vez confirmado el modelo, antes del primer EnqueueAsync.
        await using (var writer = fixture.CreateContext())
            Assert.Equal(expected, await Tree(writer).ApplyModelByInternalTaskIdAsync(root.Id));
        var applied = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync();
        Assert.NotNull(applied.AppliedAt);
        var persisted = await db.ExecutionQueueItems.AsNoTracking().SingleAsync();
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(persisted.ResultJson);
        Assert.Equal(expected, checkpoint!.PersonScopes.Keys.Order());
        var version = (await db.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Id == unit.Id)).RowVersion;
        Assert.NotEqual(originalVersion, version);
        var notices = await db.NotificationOccurrences.CountAsync();
        var audits = await db.AuditLogs.CountAsync();
        Assert.True(notices > originalNotices);
        await AssignAsync(db, seed, 2);

        async Task DeliverAsync()
        {
            await using var session = fixture.CreateContext();
            var queue = new ExecutionQueueService(session);
            var item = (await queue.GetByInternalIdAsync(root.Id))!;
            var handler = new AccessImpactQueueJobHandler(new AccessImpactService(session, PartialUpdateSqlFixture.Audit(session), null!, null!),
                new AccessImpactPopulationQuery(session), null!, null!, null!, null!, null!,
                executionQueue: queue, sodActivationGuard: new SoDActivationGuard(session), organizationUnits: Tree(session));
            await handler.HandleAsync(new(item, QueuePayload.Parse(root.PayloadJson), new SqlRuntime(fixture, root.Id)), default);
        }

        await Task.WhenAll(DeliverAsync(), DeliverAsync()).WaitAsync(TimeSpan.FromSeconds(60));
        var children = await db.ExecutionQueueItems.AsNoTracking().Where(x => x.ParentExecutionQueueItemId == root.Id).ToArrayAsync();
        Assert.Equal(expected, children.Select(x => x.EntityId!.Value).Order());
        Assert.All(children, child => Assert.Equal(ExecutionQueueTypes.AccessModelPersonReconciliation, child.JobType));
        var final = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync();
        Assert.Equal(applied.AppliedAt, final.AppliedAt);
        Assert.Equal(applied.ApplicationCheckpointJson, final.ApplicationCheckpointJson);
        Assert.Equal(version, (await db.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Id == unit.Id)).RowVersion);
        Assert.Equal(notices, await db.NotificationOccurrences.CountAsync());
        Assert.Equal(audits, await db.AuditLogs.CountAsync());
    }
}
