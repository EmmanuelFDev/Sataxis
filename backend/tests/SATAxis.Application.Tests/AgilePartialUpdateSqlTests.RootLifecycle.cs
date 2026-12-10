using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AgilePartialUpdateSqlTests
{
    public static IEnumerable<object[]> AgileRootLifecycleCases()
        => from kind in new[] { "Tribe", "Squad", "Chapter", "Guild", "Role" }
           from create in new[] { true, false }
           from stale in new[] { true, false }
           select new object[] { kind, create, stale };

    [LiveSqlServerTheory, MemberData(nameof(AgileRootLifecycleCases)), Trait("Category", "LiveConnector")]
    public async Task AgileRootsRequireTheirOwnLifecycleAuthorityVersionAndReplayCheckpoint(string kind, bool create, bool stale)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seeds = await SeedAsync(fixture);
        var seed = await PrepareRootLifecycleAsync(fixture, seeds.Single(x => x.Kind == kind), create);
        await using var db = fixture.CreateContext();
        var queue = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == "Agile" + kind && x.EntityId == seed.Id);
        using var submitted = JsonDocument.Parse(queue.PayloadJson);
        var submittedReason = submitted.RootElement.GetProperty("reason").GetString() ?? string.Empty;
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == queue.Id);
        Assert.NotNull(snapshot.ApplicationCheckpointJson);
        var originalVersion = (await EntityAsync(db, seed)).RowVersion.ToArray();
        var after = snapshot.AfterJson;
        Task Apply(SataxisDbContext context, long? id = null)
        {
            var impact = new AccessImpactService(context, PartialUpdateSqlFixture.Audit(context), null!, null!);
            return kind == "Role" ? impact.ApplyAgileRoleChangeByInternalIdAsync(seed.Id, after, id)
                : impact.ApplyAgileStructureChangeByInternalIdAsync(kind, seed.Id, after, id);
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => Apply(db));
        queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
        if (stale)
        {
            var entity = await EntityAsync(db, seed);
            switch (entity)
            {
                case AgileTribe value: value.Name += " concurrente"; break;
                case AgileSquad value: value.Name += " concurrente"; break;
                case AgileChapter value: value.Name += " concurrente"; break;
                case AgileGuild value: value.Name += " concurrente"; break;
                case AgileRole value: value.Name += " concurrente"; break;
            }
            queue.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Apply(db, queue.Id));
            await using var verifyStale = fixture.CreateContext();
            Assert.Null((await verifyStale.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == queue.Id)).AppliedAt);
            Assert.False((await EntityAsync(verifyStale, seed)).IsDeleted);
            return;
        }
        foreach (var status in new[] { ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Scheduled,
            ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Failed, ExecutionQueueStatuses.Cancelled,
            ExecutionQueueStatuses.Rejected, ExecutionQueueStatuses.Completed })
        {
            queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
            queue.Status = status; await db.SaveChangesAsync();
            Assert.Equal(status, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == queue.Id)).Status);
            await Assert.ThrowsAsync<InvalidOperationException>(() => Apply(db, queue.Id));
            Assert.Equal(originalVersion, (await EntityAsync(db, seed)).RowVersion);
            Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == queue.Id)).AppliedAt);
        }
        queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
        queue.Status = ExecutionQueueStatuses.Running;
        var jobType = queue.JobType;
        queue.JobType = "Comando ajeno"; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Apply(db, queue.Id));
        queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
        queue.JobType = jobType; queue.EntityId = seed.Id + 100; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Apply(db, queue.Id));
        queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
        queue.EntityId = seed.Id; queue.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser())
            .ApplyNowAsync(new([queue.PublicId]))).Status);
        const string worker = "prueba-raiz-agile";
        var claimed = await new ExecutionQueueService(db).ClaimNextAsync(worker, TimeSpan.FromMinutes(5));
        Assert.NotNull(claimed); Assert.Equal(queue.Id, claimed.Id);
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await Apply(db, queue.Id); await Apply(db, queue.Id);
            await using var progressDb = fixture.CreateContext(); progressDb.Database.SetCommandTimeout(5);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var progress = new ExecutionQueueService(progressDb);
            await progress.HeartbeatByInternalIdAsync(queue.Id, worker, TimeSpan.FromMinutes(5), timeout.Token);
            Assert.NotNull(await progress.UpdateOwnedProgressByInternalIdAsync(queue.Id, worker, TimeSpan.FromMinutes(5),
                new(57, 0, 1, "Raíz aplicada todavía sin commit", "raiz"), timeout.Token));
            return true;
        }, isolationLevel: IsolationLevel.Serializable);
        _registrationOutput.WriteLine($"Raíz {kind}/{(create ? "Crear" : "Eliminar")}, con heartbeat/progreso antes del commit: {elapsed.ElapsedMilliseconds} ms.");
        queue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == queue.Id);
        await db.Entry(queue).ReloadAsync(); Assert.Equal(57, queue.ProgressPercent);
        await new ExecutionQueueService(db).CompleteOwnedByInternalIdAsync(queue.Id, worker, new(true));
        await using var verify = fixture.CreateContext();
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == queue.Id)).AppliedAt);
        var applied = await EntityIncludingDeletedAsync(verify, seed);
        Assert.Equal(!create, applied.IsDeleted);
        if (create) Assert.Equal("Activo", ReadEntityStatus(applied));
        Assert.NotEqual(originalVersion, applied.RowVersion);
        var appliedAudit = await verify.AuditLogs.SingleAsync(x => x.Action == "ApplyAgileModelChange");
        Assert.Equal(submittedReason, appliedAudit.Justification);
        using var context = JsonDocument.Parse(appliedAudit.OperationReasonContextJson);
        Assert.Equal(queue.PublicId.ToString(), context.RootElement.GetProperty("originTaskId").GetString());
    }

    private static async Task<Seed> PrepareRootLifecycleAsync(PartialUpdateSqlFixture fixture, Seed existing, bool create)
    {
        await using var db = fixture.CreateContext(); var service = Service(db);
        if (!create)
        {
            if (existing.Kind == "Tribe") { db.AgileSquads.RemoveRange(await db.AgileSquads.ToArrayAsync()); await db.SaveChangesAsync(); }
            if (existing.Kind == "Role") await service.DeleteRoleModelAsync(existing.PublicId, "Baja gobernada de prueba");
            else await service.DeleteStructureAsync(existing.Kind, existing.PublicId, "Baja gobernada de prueba");
            return existing;
        }
        if (existing.Kind == "Role")
        {
            var result = await service.SaveRoleModelAsync(null, new("ROL-NUEVO", "Rol nuevo", "Alta gobernada", "Activo", null, null, "Alta de prueba"));
            var row = await db.AgileRoles.SingleAsync(x => x.PublicId == result.Id);
            return new("Role", row.Id, row.PublicId);
        }
        var people = Enumerable.Range(1, 3).Select(i => new Person { EmployeeNumber = "ALTA-" + i, FirstName = "Alta", LastName = i.ToString() }).ToArray();
        db.AddRange(people); await db.SaveChangesAsync();
        var current = (await service.GetStructureAsync(existing.Kind, existing.PublicId))!;
        var request = AgileStructureUpdateContract.FromModel(current) with
        {
            Code = "NUEVO-" + existing.Kind, Name = "Estructura nueva", Status = "Activo", Reason = "Alta gobernada de prueba",
            OwnerPersonId = existing.Kind == "Squad" ? null : people[0].PublicId,
            ProductOwnerPersonId = existing.Kind == "Squad" ? people[0].PublicId : null,
            TechnicalLeadPersonId = existing.Kind == "Squad" ? people[1].PublicId : null,
            FunctionalOwnerPersonId = existing.Kind == "Squad" ? people[2].PublicId : null
        };
        var created = await service.SaveStructureAsync(existing.Kind, null, request);
        return new(existing.Kind, created.InternalId, created.Id);
    }

    private static async Task<PublicEntity> EntityIncludingDeletedAsync(SataxisDbContext db, Seed seed) => seed.Kind switch
    {
        "Tribe" => await db.AgileTribes.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.Id),
        "Squad" => await db.AgileSquads.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.Id),
        "Chapter" => await db.AgileChapters.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.Id),
        "Guild" => await db.AgileGuilds.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.Id),
        _ => await db.AgileRoles.IgnoreQueryFilters().SingleAsync(x => x.Id == seed.Id)
    };
}
