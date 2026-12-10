using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class PositionModelApplicationSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task IdentitySingleFinal194WaitsForNineteenWorkerChildrenAndSixExhaustedRetries(bool activate)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        long rootId; Guid operation; long personId; long requester;
        await using (var db = fixture.CreateContext())
        {
            var seed = await SeedAsync(db); var actors = await ActorsAsync(db); requester = actors.Requester.Id;
            var person = seed.People[0]; person.FirstName = "Ana"; person.LastName = "Fernández";
            person.EmploymentStatus = activate ? "Active" : "Inactive"; personId = person.Id;
            var root = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AgilePersonLifecycle, EntityType = nameof(Person),
                EntityId = person.Id, OperationType = activate ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate,
                Status = "Running", RequestedBySysUserId = requester };
            db.Add(root); await db.SaveChangesAsync(); rootId = root.Id; operation = root.PublicId;
            db.Add(new AccessChangeEntitySnapshot { ExecutionQueueItemId = root.Id, EntityType = nameof(Person), EntityId = person.Id,
                BeforeJson = "{}", AfterJson = "{}", AppliedAt = DateTimeOffset.UtcNow, Status = AccessChangeSnapshotStatuses.Applied });
            await db.SaveChangesAsync();
            await FormalCatalogNotice.CaptureAsync(db, person, [root.OperationType], [person.Id], default, root.Id);
            var children = Enumerable.Range(0, 19).Select(i => new ExecutionQueueItem { JobType = "SingleFinal194.Child",
                EntityType = nameof(Person), EntityId = person.Id, ParentExecutionQueueItemId = root.Id,
                OperationType = i < 13 ? "Complete" : "Fail", Status = "Queued", MaxAttempts = 3,
                RequestedBySysUserId = requester, AvailableAt = DateTimeOffset.UtcNow.AddSeconds(-1) }).ToArray();
            db.AddRange(children); await db.SaveChangesAsync();
            foreach (var child in children.Skip(13)) db.Add(new ExecutionQueueItemResource { ExecutionQueueItemId = child.Id,
                ResourceKey = "single-final-194:" + child.PublicId, ResourceSequence = 1, SafeDescription = "Reserva de prueba" });
            root.Status = "Completed"; root.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
            Assert.False(await db.NotificationOccurrences.AnyAsync(x => x.Kind == "ProcessResult"));
        }
        var services = new ServiceCollection(); services.AddLogging(); services.AddSingleton(fixture.Options);
        services.AddScoped<SataxisDbContext>(); services.AddScoped<IExecutionQueueService>(sp => new ExecutionQueueService(sp.GetRequiredService<SataxisDbContext>()));
        await using var provider = services.BuildServiceProvider();
        var handler = new SingleFinalChildHandler();
        var dispatcher = new ExecutionQueueJobDispatcher([handler], new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
        for (var step = 0; step < 31; step++)
        {
            await using var claimDb = fixture.CreateContext(); var queue = new ExecutionQueueService(claimDb);
            var item = await queue.ClaimNextAsync("worker-single-final", TimeSpan.FromMinutes(10)); Assert.NotNull(item);
            await using var runtime = new ExecutionQueueJobRuntime(provider.GetRequiredService<IServiceScopeFactory>(),
                NullLogger<ExecutionQueueJobRuntime>.Instance, item.Id, "worker-single-final", TimeSpan.FromMinutes(10), 1, 1,
                CancellationToken.None, heartbeatInterval: TimeSpan.FromHours(1));
            await runtime.StartAsync(default);
            var completion = await dispatcher.ProcessAsync(item, runtime, default);
            await using var closeDb = fixture.CreateContext();
            await new ExecutionQueueService(closeDb).CompleteOwnedByInternalIdAsync(item.Id, "worker-single-final", completion);
            if (step < 30) Assert.False(await closeDb.NotificationOccurrences.AnyAsync(x => x.Kind == "ProcessResult"));
            // Quitar sólo el backoff temporal en la BD aislada: se conservan los tres intentos reales.
            await closeDb.ExecutionQueueItems.Where(x => x.Status == "Retry")
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.AvailableAt, DateTimeOffset.UtcNow.AddSeconds(-1)));
        }
        await using var verify = fixture.CreateContext();
        var final = Assert.Single(await verify.NotificationOccurrences.Where(x => x.Kind == "ProcessResult").ToArrayAsync());
        Assert.Equal(operation, final.SourceId); Assert.Equal("Error", final.Severity);
        Assert.Equal("Identidad Ana Fernández " + (activate ? "activada" : "desactivada") + ": revisión de accesos finalizada con errores", final.Title);
        Assert.Equal($"Ana Fernández quedó {(activate ? "activa" : "inactiva")} y la revisión de sus accesos finalizó con errores.", final.Summary);
        Assert.DoesNotContain("Diagnóstico privado", final.Summary);
        Assert.Single(await verify.NotificationOccurrences.Where(x => x.Kind == "ProcessStarted").ToArrayAsync());
        Assert.False(await verify.NotificationOccurrences.AnyAsync(x => x.Kind == "ProcessAttention"));
        var failures = await verify.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == rootId && x.Status == "Failed").ToArrayAsync();
        Assert.Equal(6, failures.Length); Assert.All(failures, x => { Assert.Equal(3, x.Attempts); Assert.Equal(3, x.MaxAttempts); });
        Assert.Equal(13, await verify.ExecutionQueueItems.CountAsync(x => x.ParentExecutionQueueItemId == rootId && x.Status == "Completed"));
        Assert.Equal(6, await verify.Set<ExecutionQueueItemResource>().CountAsync(x => !x.IsDeleted));
        Assert.Equal(requester, Assert.Single(await verify.UserNotifications.Where(x => x.NotificationOccurrenceId == final.Id).ToArrayAsync()).RecipientSysUserId);
        var copy = await verify.UserNotifications.SingleAsync(x => x.NotificationOccurrenceId == final.Id);
        copy.IsRead = true; copy.ReadAt = DateTimeOffset.UtcNow; copy.IsArchived = true; await verify.SaveChangesAsync();
        foreach (var failed in failures) { failed.FinishedAt = DateTimeOffset.UtcNow; failed.ErrorMessage = "Evidencia enriquecida"; }
        await verify.SaveChangesAsync();
        Assert.Single(await verify.NotificationOccurrences.Where(x => x.Kind == "ProcessResult").ToArrayAsync());
        Assert.True(copy.IsRead); Assert.True(copy.IsArchived);
        Assert.Equal(activate ? "Active" : "Inactive", (await verify.Persons.SingleAsync(x => x.Id == personId)).EmploymentStatus);
        Assert.True(handler.Calls == 31);
    }

    [LiveSqlServerTheory, InlineData("Failed"), InlineData("VerificationPending"), Trait("Category", "LiveConnector")]
    public async Task SharedAccessSingleFinal194ClosesBothCausesWithoutReleasingSafetyResources(string accessStatus)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db); var actors = await ActorsAsync(db);
        var roots = seed.People.Take(2).Select(person => new ExecutionQueueItem { JobType = ExecutionQueueTypes.AgilePersonLifecycle,
            EntityType = nameof(Person), EntityId = person.Id, OperationType = ExecutionOperationTypes.Deactivate,
            Status = "Running", RequestedBySysUserId = actors.Requester.Id }).ToArray();
        db.AddRange(roots); await db.SaveChangesAsync();
        for (var i = 0; i < roots.Length; i++)
        {
            seed.People[i].EmploymentStatus = "Inactive";
            await FormalCatalogNotice.CaptureAsync(db, seed.People[i], [ExecutionOperationTypes.Deactivate], [seed.People[i].Id], default, roots[i].Id);
        }
        var access = new AccessRemediationTask { TaskNumber = "RMD-SHARED194", Status = AccessRemediationStatuses.Approved,
            IsDryRunOnly = false, CreatedBySysUserId = actors.Requester.Id };
        db.Add(access); await db.SaveChangesAsync();
        var child = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessRemediationExecution,
            EntityType = nameof(AccessRemediationTask), EntityId = access.Id, ParentExecutionQueueItemId = roots[0].Id, Status = "Queued" };
        db.Add(child); await db.SaveChangesAsync();
        db.AddRange(roots.Select(root => new AccessRemediationTaskOrigin { AccessRemediationTaskId = access.Id, ExecutionQueueItemId = root.Id }));
        db.Add(new ExecutionQueueItemResource { ExecutionQueueItemId = child.Id, ResourceKey = "shared194", ResourceSequence = 1 });
        foreach (var root in roots) { root.Status = "Completed"; root.FinishedAt = DateTimeOffset.UtcNow; }
        await db.SaveChangesAsync(); Assert.False(await db.NotificationOccurrences.AnyAsync(x => x.Kind == "ProcessResult"));
        access.Status = accessStatus; access.ExecutedAt = accessStatus == "VerificationPending" ? DateTimeOffset.UtcNow : null;
        child.Status = "Failed"; child.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var finals = await db.NotificationOccurrences.Where(x => x.Kind == "ProcessResult").ToArrayAsync();
        Assert.Equal(2, finals.Length); Assert.All(finals, final => Assert.Equal("Error", final.Severity));
        Assert.Equal(roots.Select(x => x.PublicId).Order(), finals.Select(x => x.SourceId).Order());
        Assert.False(await db.NotificationOccurrences.AnyAsync(x => x.Kind == "ProcessAttention" || x.Kind == "AccessExecutionResult"));
        Assert.False((await db.Set<ExecutionQueueItemResource>().SingleAsync()).IsDeleted);
        Assert.Equal(accessStatus, (await db.AccessRemediationTasks.SingleAsync()).Status);
        Assert.Null(access.VerifiedAt);
        // Recuperar sólo un acceso mantiene el hecho histórico y permite un único éxito completo.
        var personal = await db.UserNotifications.Where(x => finals.Select(f => f.Id).Contains(x.NotificationOccurrenceId)).ToArrayAsync();
        foreach (var copy in personal) { copy.IsRead = true; copy.IsArchived = true; copy.ReadAt = DateTimeOffset.UtcNow; }
        access.Status = AccessRemediationStatuses.Verified; access.VerifiedAt = DateTimeOffset.UtcNow;
        (await db.Set<ExecutionQueueItemResource>().SingleAsync()).IsDeleted = true;
        child.Status = "Completed"; child.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        Assert.Equal(4, await db.NotificationOccurrences.CountAsync(x => x.Kind == "ProcessResult"));
        child.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        Assert.Equal(4, await db.NotificationOccurrences.CountAsync(x => x.Kind == "ProcessResult"));
        Assert.All(personal, x => { Assert.True(x.IsRead); Assert.True(x.IsArchived); });
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task GenericSingleFinal194IncludesUnknownChildFailuresAndIgnoresDeliveryFailures(bool businessFailure)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var actors = await ActorsAsync(db);
        var root = new ExecutionQueueItem { JobType = "SingleFinal194.UnknownRoot", Status = "Running", RequestedBySysUserId = actors.Requester.Id };
        db.Add(root); await db.SaveChangesAsync();
        var child = new ExecutionQueueItem { JobType = "SingleFinal194.UnknownChild", ParentExecutionQueueItemId = root.Id, Status = "Retry" };
        var delivery = new ExecutionQueueItem { JobType = ExecutionQueueTypes.Notification, ParentExecutionQueueItemId = root.Id,
            Status = "Failed", FinishedAt = DateTimeOffset.UtcNow };
        db.AddRange(child, delivery); root.Status = "Completed"; root.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        Assert.False(await db.NotificationOccurrences.AnyAsync(x => x.Kind == "ProcessResult"));
        child.Status = "Completed"; child.ResultJson = businessFailure ? "{\"status\":\"Failed\"}" : "{}";
        child.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var final = Assert.Single(await db.NotificationOccurrences.Where(x => x.Kind == "ProcessResult").ToArrayAsync());
        Assert.Equal(root.PublicId, final.SourceId); Assert.Equal(businessFailure ? "Error" : "Success", final.Severity);
        root.FinishedAt = DateTimeOffset.UtcNow; child.FinishedAt = DateTimeOffset.UtcNow; delivery.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        Assert.Single(await db.NotificationOccurrences.Where(x => x.Kind == "ProcessResult").ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DirectConcurrentSingleFinal194SerializesDecisionAndRollbackPreservesTheAppliedModel()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var scope = await AppliedControlScopeAsync(fixture);
        byte[] appliedVersion;
        await using (var db = fixture.CreateContext())
        {
            appliedVersion = (await db.Positions.SingleAsync()).RowVersion.ToArray();
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync();
                foreach (var child in await db.ExecutionQueueItems.Where(x => x.ParentExecutionQueueItemId == scope.Root.Id).ToArrayAsync())
                { child.Status = "Failed"; child.FinishedAt = DateTimeOffset.UtcNow; }
                await db.SaveChangesAsync();
                Assert.Single(await db.NotificationOccurrences.Where(x => x.Kind == "ProcessResult").ToArrayAsync());
                await transaction.RollbackAsync();
            });
        }
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readers = 0;
        async Task Finish(long id)
        {
            await using var db = fixture.CreateContext(); var child = await db.ExecutionQueueItems.SingleAsync(x => x.Id == id);
            child.Status = "Failed"; child.FinishedAt = DateTimeOffset.UtcNow;
            if (Interlocked.Increment(ref readers) == 2) ready.SetResult();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await db.SaveChangesAsync();
        }
        await using (var check = fixture.CreateContext()) Assert.False(await check.NotificationOccurrences.AnyAsync(x => x.Kind == "ProcessResult"));
        await Task.WhenAll(scope.Children.Select(x => Finish(x.Id)));
        await using var verify = fixture.CreateContext();
        var final = Assert.Single(await verify.NotificationOccurrences.Where(x => x.Kind == "ProcessResult").ToArrayAsync());
        Assert.Equal("Error", final.Severity);
        Assert.Equal(2, await verify.UserNotifications.CountAsync(x => x.NotificationOccurrenceId == final.Id));
        Assert.Equal(appliedVersion, (await verify.Positions.SingleAsync()).RowVersion);
    }

    private sealed class SingleFinalChildHandler : IExecutionQueueJobHandler
    {
        internal int Calls { get; private set; }
        public bool IsFallback => false;
        public bool CanHandle(string jobType) => jobType == "SingleFinal194.Child";
        public Task<object> HandleAsync(ExecutionQueueJobContext context, CancellationToken ct)
        {
            Calls++;
            if (context.Item.OperationType == "Fail") throw new TimeoutException("Diagnóstico privado: Conector SQL de prueba no disponible");
            return Task.FromResult<object>(new { status = "Completed" });
        }
    }
}
