using System.Data;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Application.Tests;

public sealed class ApplicationConnectorDeletionBatchSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CombinedRemovalExecutesEveryLinkAndPreservesApprovalHistoryAndRetries()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var tasks = await PrepareAsync(fixture, seed);
        await using (var db = fixture.CreateContext())
        {
            // Dos Workers no pueden aplicar simultáneamente las bajas del agregado.
            foreach (var task in await db.ExecutionQueueItems.ToListAsync()) task.Status = ExecutionQueueStatuses.Queued;
            await db.SaveChangesAsync();
            Assert.NotNull(await new ExecutionQueueService(db).ClaimNextAsync("prueba-bajas-1", TimeSpan.FromMinutes(1)));
        }
        await using (var db = fixture.CreateContext())
            Assert.Null(await new ExecutionQueueService(db).ClaimNextAsync("prueba-bajas-2", TimeSpan.FromMinutes(1)));

        // También debe funcionar fuera del orden en que se prepararon los vínculos.
        foreach (var task in tasks.Reverse()) await ApplyAsync(fixture, task);

        await using var check = fixture.CreateContext();
        Assert.Single(await check.BusinessApplicationConnectors.Where(x => x.BusinessApplicationId == seed.ApplicationId).ToListAsync());
        Assert.Equal(4, await check.BusinessApplicationConnectors.CountAsync(x => x.BusinessApplicationId == seed.ForeignApplicationId));
        Assert.Equal(3, await check.BusinessApplicationConnectors.IgnoreQueryFilters()
            .CountAsync(x => x.BusinessApplicationId == seed.ApplicationId && x.IsDeleted && x.ExternalApplicationIdentifier == "123"));
        foreach (var task in tasks)
        {
            var snapshot = await check.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id);
            Assert.NotNull(snapshot.AppliedAt);
            using var payload = JsonDocument.Parse(task.PayloadJson);
            Assert.Equal(payload.RootElement.GetProperty("beforeJson").GetString(), snapshot.BeforeJson);
            Assert.Equal(payload.RootElement.GetProperty("afterJson").GetString(), snapshot.AfterJson);
            var persisted = await check.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
            Assert.Equal(ExecutionQueueStatuses.Completed, persisted.Status);
            Assert.Contains(ApplicationConnectorDeletionCheckpoint.ResultProperty, snapshot.ApplicationCheckpointJson!);
            Assert.DoesNotContain(ApplicationConnectorDeletionCheckpoint.ResultProperty, persisted.ResultJson);
            var projected = (await new ExecutionQueueService(check).GetByInternalIdAsync(task.Id))!;
            Assert.Contains(ApplicationConnectorDeletionCheckpoint.ResultProperty, projected.ResultJson);
            Assert.DoesNotContain(ApplicationConnectorDeletionCheckpoint.ResultProperty,
                ExecutionQueuePublicSerialization.SanitizeJson(projected.ResultJson));
        }
        var version = (await check.BusinessApplications.SingleAsync(x => x.Id == seed.ApplicationId)).RowVersion.ToArray();
        var auditCount = await check.AuditLogs.CountAsync();
        await ApplyAsync(fixture, tasks[0]);
        check.ChangeTracker.Clear();
        Assert.Equal(version, (await check.BusinessApplications.SingleAsync(x => x.Id == seed.ApplicationId)).RowVersion);
        Assert.Equal(auditCount, await check.AuditLogs.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task BatchRejectsProfileChangesEvenWhenRestored() => VerifyUnrelatedChangeAsync("profile");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task BatchRejectsChangesToRetainedSibling() => VerifyUnrelatedChangeAsync("sibling");

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public Task BatchRejectsChangesToItsOwnLink() => VerifyUnrelatedChangeAsync("link");

    private static async Task VerifyUnrelatedChangeAsync(string change)
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var tasks = await PrepareAsync(fixture, seed);
        await ApplyAsync(fixture, tasks[0]);
        await using (var db = fixture.CreateContext())
        {
            if (change == "profile")
            {
                var app = await db.BusinessApplications.SingleAsync(x => x.Id == seed.ApplicationId);
                var original = app.Description;
                app.Description = "Cambio ajeno";
                await db.SaveChangesAsync();
                app.Description = original;
            }
            else
            {
                var linkId = change == "link" ? tasks[1].EntityId : seed.Links[^1];
                (await db.BusinessApplicationConnectors.SingleAsync(x => x.Id == linkId)).ExternalApplicationIdentifier = "999";
            }
            await db.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => ApplyAsync(fixture, tasks[1]));
        await AssertPendingAsync(fixture, tasks[1]);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SeparateRemovalRequestsCannotAuthorizeEachOthersVersionChanges()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        await using (var db = fixture.CreateContext())
        {
            foreach (var connector in seed.Connectors.Take(2))
                Assert.Equal(UseCaseHttpStatus.Created, (await Service(db).DeleteBusinessApplicationConnectorAsync(
                    seed.ApplicationPublicId, connector, deletionBatchId: Guid.NewGuid())).Status);
        }
        await using var read = fixture.CreateContext();
        var tasks = await read.ExecutionQueueItems.OrderBy(x => x.Id).ToArrayAsync();
        await ApplyAsync(fixture, tasks[0]);
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => ApplyAsync(fixture, tasks[1]));
        await AssertPendingAsync(fixture, tasks[1]);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MissingAppliedVersionEvidenceCannotAuthorizeAnotherRemoval()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var tasks = await PrepareAsync(fixture, seed);
        await ApplyAsync(fixture, tasks[0]);
        await using (var db = fixture.CreateContext())
        {
            (await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == tasks[0].Id)).ApplicationCheckpointJson = "{}";
            await db.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() => ApplyAsync(fixture, tasks[1]));
        await AssertPendingAsync(fixture, tasks[1]);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task FailedRemovalRollsBackVersionEvidenceAuditAndLinkBeforeRetry()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var tasks = await PrepareAsync(fixture, seed);
        await ApplyAsync(fixture, tasks[0]);
        byte[] version;
        int auditCount;
        await using (var db = fixture.CreateContext())
        {
            version = (await db.BusinessApplications.SingleAsync(x => x.Id == seed.ApplicationId)).RowVersion;
            auditCount = await db.AuditLogs.CountAsync();
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == tasks[1].Id)).Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
        }
        var failure = new FailWhenMarkingApplied();
        await using (var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(failure).Options))
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db)
                .ApplyDeleteBusinessApplicationConnectorByInternalIdAsync(tasks[1].EntityId!.Value, tasks[1].Id));
        Assert.True(failure.Triggered);
        await AssertPendingAsync(fixture, tasks[1]);
        await using (var db = fixture.CreateContext())
        {
            Assert.Equal(version, (await db.BusinessApplications.SingleAsync(x => x.Id == seed.ApplicationId)).RowVersion);
            Assert.Equal(auditCount, await db.AuditLogs.CountAsync());
            Assert.DoesNotContain(ApplicationConnectorDeletionCheckpoint.ResultProperty,
                (await db.ExecutionQueueItems.SingleAsync(x => x.Id == tasks[1].Id)).ResultJson);
            Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == tasks[1].Id)).ApplicationCheckpointJson);
        }
        await ApplyAsync(fixture, tasks[1]);
        await ApplyAsync(fixture, tasks[2]);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task BatchStillRejectsTechnicalAccessAddedAfterApproval()
    {
        await using var fixture = Fixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var tasks = await PrepareAsync(fixture, seed);
        await ApplyAsync(fixture, tasks[0]);
        await using var db = fixture.CreateContext();
        var link = await db.BusinessApplicationConnectors.SingleAsync(x => x.Id == tasks[1].EntityId);
        db.Add(new TechnicalRole { MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, Code = "BLOQUEO", Name = "Acceso posterior", Status = "Inactive",
            BusinessApplicationId = seed.ApplicationId, ConnectorId = link.ConnectorId });
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == tasks[1].Id);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await Service(db)
            .ApplyDeleteBusinessApplicationConnectorByInternalIdAsync(link.Id, task.Id)).Status);
        await AssertPendingAsync(fixture, tasks[1]);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task BatchApplicationKeepsQueueAvailableAndSurvivesReplacingItsOperationalResult()
    {
        await using var fixture = Fixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture); var tasks = await PrepareAsync(fixture, seed);
        foreach (var task in tasks)
        {
            await using var db = fixture.CreateContext();
            var running = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
            running.Status = ExecutionQueueStatuses.Running; running.LockedByWorkerName = "worker-lote";
            running.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10); await db.SaveChangesAsync();
            await SataxisEfTransaction.ExecuteAsync(db, async ct =>
            {
                Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db)
                    .ApplyDeleteBusinessApplicationConnectorByInternalIdAsync(task.EntityId!.Value, task.Id, ct)).Status);
                await using var progressDb = fixture.CreateContext(); progressDb.Database.SetCommandTimeout(5);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                var queue = new ExecutionQueueService(progressDb);
                await queue.HeartbeatByInternalIdAsync(task.Id, "worker-lote", TimeSpan.FromMinutes(10), timeout.Token);
                var progress = await queue.UpdateOwnedProgressByInternalIdAsync(task.Id, "worker-lote", TimeSpan.FromMinutes(10),
                    new(61, 1, 3, "Retiro de vínculo dentro de la transacción", "lote-v1"), timeout.Token);
                Assert.Equal(61, progress!.ProgressPercent);
            }, isolationLevel: IsolationLevel.Serializable);
            db.ChangeTracker.Clear();
            // La continuación del lote depende de comprobantes aplicados, no del resultado de la cola.
            running = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
            running.ResultJson = "{\"success\":true}"; running.Status = ExecutionQueueStatuses.Completed;
            await db.SaveChangesAsync();
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(3, await verify.AccessChangeEntitySnapshots.CountAsync(x => x.AppliedAt != null));
        Assert.Single(await verify.BusinessApplicationConnectors.Where(x => x.BusinessApplicationId == seed.ApplicationId).ToArrayAsync());
    }

    private static PartialUpdateSqlFixture Fixture() => new();

    private static TechnicalCatalogLifecycleService Service(SataxisDbContext db) => new(db, PartialUpdateSqlFixture.Audit(db),
        new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()), new AccessImpactPopulationQuery(db));

    private static async Task<ExecutionQueueItem[]> PrepareAsync(PartialUpdateSqlFixture fixture, Seed seed)
    {
        await using var db = fixture.CreateContext();
        // Este fixture prueba el retiro de vínculos del mismo lote. El guardado de
        // definición completa ya conserva todo el cambio en una propuesta raíz.
        var batchId = Guid.NewGuid();
        foreach (var connector in seed.Connectors.Take(3))
            Assert.Equal(UseCaseHttpStatus.Created, (await Service(db).DeleteBusinessApplicationConnectorAsync(
                seed.ApplicationPublicId, connector, deletionBatchId: batchId)).Status);
        var tasks = await db.ExecutionQueueItems.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(3, tasks.Length);
        var batches = tasks.Select(x =>
        {
            using var payload = JsonDocument.Parse(x.PayloadJson);
            using var before = JsonDocument.Parse(payload.RootElement.GetProperty("beforeJson").GetString()!);
            return before.RootElement.GetProperty("DeletionBatchId").GetGuid();
        }).Distinct().ToArray();
        Assert.NotEqual(Guid.Empty, Assert.Single(batches));
        return tasks;
    }

    private static async Task ApplyAsync(PartialUpdateSqlFixture fixture, ExecutionQueueItem task)
    {
        await using (var db = fixture.CreateContext())
        {
            (await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id)).Status = ExecutionQueueStatuses.Running;
            await db.SaveChangesAsync();
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db)
                .ApplyDeleteBusinessApplicationConnectorByInternalIdAsync(task.EntityId!.Value, task.Id)).Status);
        }
        await using var complete = fixture.CreateContext();
        var result = await new ExecutionQueueService(complete).CompleteByInternalIdAsync(task.Id, new(true, "{\"success\":true}"));
        Assert.Equal(ExecutionQueueStatuses.Completed, result!.Status);
    }

    private static async Task AssertPendingAsync(PartialUpdateSqlFixture fixture, ExecutionQueueItem task)
    {
        await using var db = fixture.CreateContext();
        Assert.False((await db.BusinessApplicationConnectors.IgnoreQueryFilters().SingleAsync(x => x.Id == task.EntityId)).IsDeleted);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt);
    }

    private static async Task<Seed> SeedAsync(PartialUpdateSqlFixture fixture)
    {
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "SQL", Name = "Plataforma de prueba" };
        var app = new BusinessApplication { Code = "APP", Name = "Aplicación de prueba" };
        var foreign = new BusinessApplication { Code = "OTRA", Name = "Aplicación ajena" };
        db.AddRange(platform, app, foreign);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "SQL", Name = "Conexión ficticia", TechnicalPlatformId = platform.Id };
        db.Add(connection);
        await db.SaveChangesAsync();
        var connectors = Enumerable.Range(1, 4).Select(i => new Connector { Code = "C" + i, Name = "Conector " + i, TechnicalConnectionId = connection.Id }).ToArray();
        db.AddRange(connectors);
        await db.SaveChangesAsync();
        var links = connectors.Select(x => new BusinessApplicationConnector { BusinessApplicationId = app.Id,
            ConnectorId = x.Id, ExternalApplicationIdentifier = "123" }).ToArray();
        db.AddRange(links);
        db.AddRange(connectors.Select(x => new BusinessApplicationConnector { BusinessApplicationId = foreign.Id,
            ConnectorId = x.Id, ExternalApplicationIdentifier = "456" }));
        await db.SaveChangesAsync();
        return new(app.Id, app.PublicId, foreign.Id, connectors.Select(x => x.PublicId).ToArray(), links.Select(x => x.Id).ToArray());
    }

    private sealed record Seed(long ApplicationId, Guid ApplicationPublicId, long ForeignApplicationId, Guid[] Connectors, long[] Links);

    private sealed class FailWhenMarkingApplied : SaveChangesInterceptor
    {
        public bool Triggered { get; private set; }
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<AccessChangeEntitySnapshot>()
                .Any(x => x.State == EntityState.Modified && x.Entity.AppliedAt.HasValue))
            {
                Triggered = true;
                throw new InvalidOperationException("Fallo de prueba después de guardar la evidencia del lote.");
            }
            return ValueTask.FromResult(result);
        }
    }
}
