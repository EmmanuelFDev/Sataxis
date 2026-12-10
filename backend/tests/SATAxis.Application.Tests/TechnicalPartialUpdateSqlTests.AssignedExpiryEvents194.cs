using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task AssignedExceptionExpiryEvent194WaitsForItsWorkerAndPreservesTheOtherAccessOrigin()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var focus = new Person { EmployeeNumber = "VENCIMIENTO-ALCANZADA194", FirstName = "Persona", LastName = "Alcanzada" };
        var other = new Person { EmployeeNumber = "VENCIMIENTO-AJENA194", FirstName = "Persona", LastName = "Ajena" };
        setup.AddRange(focus, other); await setup.SaveChangesAsync();
        var graph = await AssignedCatalogEvent194Sql.SeedAccessAsync(setup, focus, other);
        var account = await setup.Accounts.SingleAsync(x => x.PersonId == focus.Id);
        var deviation = new AccessDeviation { DeviationNumber = "VENCIMIENTO194", PersonId = focus.Id, AccountId = account.Id,
            TechnicalPermissionId = graph.Shared.Id, DeviationType = AccessDeviationTypes.UnauthorizedAccess, Status = AccessDeviationStatuses.Open };
        setup.Add(deviation); await setup.SaveChangesAsync();
        var boundary = DateTimeOffset.UtcNow.AddMinutes(-1);
        var exception = new AccessPolicyException { Status = "Active", ExpiresAt = boundary, AccessDeviationId = deviation.Id,
            ApprovedBySysUserId = actors.Requester.Id, Justification = "Motivo privado de vencimiento" };
        setup.Add(exception); await setup.SaveChangesAsync();
        var type = $"AccessPolicyExceptionExpiration:{boundary.UtcTicks}";
        var scope = new PolicyAccessReconciliationScope([], [], [graph.Shared.Id], ReconcileRemovedTargets: true,
            AccountIds: [account.Id], RemovedTechnicalPermissionIds: [graph.Shared.Id], GrantTechnicalRoleIds: [], GrantTechnicalPermissionIds: []);
        setup.Add(new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, EntityType = type, EntityId = exception.Id,
            OperationType = ExecutionOperationTypes.Reconcile, RequestSource = "SATAxis.AccessPolicyException", RequestedBySysUserId = actors.Requester.Id,
            Status = ExecutionQueueStatuses.Queued, AvailableAt = DateTimeOffset.UtcNow,
            PayloadJson = JsonSerializer.Serialize(new { entityType = "AccessPolicyExceptionReconciliation", entityId = exception.Id,
                personIds = new[] { focus.Id }, execute = true, dryRun = false, expirationAt = boundary.AddTicks(1), reason = "Vencimiento efectivo" }),
            ResultJson = new PolicyAccessReconciliationCheckpoint(type, exception.Id, new Dictionary<long, PolicyAccessReconciliationScope> { [focus.Id] = scope }).Write("{}") });
        await setup.SaveChangesAsync();
        var actor = new GovernanceActor(actors.Requester); await using var db = new SataxisDbContext(fixture.Options, actor);
        var queue = new ExecutionQueueService(db, actor);
        var work = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("vencimiento-asignado194", TimeSpan.FromMinutes(5)));
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!,
            AgileGovernedLifecycleRuntimeTests.RecipientAccessWithoutExternalEffects(), modelTasks: new AccessChangeTaskApplicationService(db, actor));
        var handler = new AccessImpactQueueJobHandler(impact, new AccessImpactPopulationQuery(db), null!, null!, null!, null!, null!, executionQueue: queue);
        var runtime = new AssignedExceptionExpiryRuntime194(fixture, work.Id);
        var result = await handler.HandleAsync(new(work, QueuePayload.Parse(work.PayloadJson), runtime), default);
        var start = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        Assert.Equal("ProcessStarted", start.Kind);
        await handler.HandleAsync(new((await queue.GetByInternalIdAsync(work.Id))!, QueuePayload.Parse(work.PayloadJson), runtime), default);
        db.ChangeTracker.Clear();
        Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(work.Id, "vencimiento-asignado194", new(true, JsonSerializer.Serialize(result))));
        for (var step = 0; step < 8 && !await db.NotificationOccurrences.AnyAsync(x => x.SourceId == work.PublicId && x.Kind == "ProcessResult"); step++)
        {
            var child = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("vencimiento-asignado194", TimeSpan.FromMinutes(5)));
            var row = await db.ExecutionQueueItems.SingleAsync(x => x.Id == child.Id);
            Assert.Equal(work.Id, row.ParentExecutionQueueItemId); Assert.Equal(focus.Id, row.EntityId);
            var childResult = await handler.HandleAsync(new(child, QueuePayload.Parse(child.PayloadJson), new AssignedExceptionExpiryRuntime194(fixture, child.Id)), default);
            db.ChangeTracker.Clear();
            Assert.NotNull(await queue.CompleteOwnedByInternalIdAsync(child.Id, "vencimiento-asignado194", new(true, JsonSerializer.Serialize(childResult))));
        }
        await using var verify = fixture.CreateContext();
        var facts = await verify.NotificationOccurrences.ToArrayAsync(); Assert.Equal(2, facts.Length);
        var final = Assert.Single(facts, x => x.Kind == "ProcessResult"); Assert.Equal("Success", final.Severity); Assert.Equal(start.SourceId, final.SourceId);
        foreach (var fact in facts)
        {
            Assert.Equal(exception.PublicId, fact.ResourceId); Assert.DoesNotContain("Motivo privado", fact.Summary);
            Assert.Equal(new[] { actors.Requester.Id }, await verify.UserNotifications.Where(x => x.NotificationOccurrenceId == fact.Id).Select(x => x.RecipientSysUserId).OrderBy(x => x).ToArrayAsync());
        }
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync());
        var expected = await new EffectiveAccessCalculationService(verify).CalculateAsync(focus.Id, DateTimeOffset.UtcNow);
        Assert.Contains(expected!.Permissions, x => x.AccessId == graph.Shared.Id && x.Expected);
        var unaffected = await new EffectiveAccessCalculationService(verify).CalculateAsync(other.Id, DateTimeOffset.UtcNow);
        Assert.Contains(unaffected!.Permissions, x => x.AccessId == graph.Unrelated.Id && x.Expected);
        var jobs = await verify.ExecutionQueueItems.ToArrayAsync();
        Assert.All(jobs, job => { Assert.Equal(ExecutionQueueStatuses.Completed, job.Status); Assert.Equal(1, job.Attempts); });
        var finished = Assert.Single(jobs, x => x.Id == work.Id);
        Assert.Empty(PolicyAccessReconciliationCheckpoint.Read(finished.ResultJson)!.PersonScopes[focus.Id].GrantTechnicalPermissionIds!);
    }

    private sealed class AssignedExceptionExpiryRuntime194(PartialUpdateSqlFixture fixture, long id) : IExecutionQueueJobRuntime
    {
        public CancellationToken Token => default;
        public Task EnsureCanContinueAsync(CancellationToken ct) { ct.ThrowIfCancellationRequested(); return Task.CompletedTask; }
        public async Task UpdateProgressAsync(int? percent, long? current, long? total, string message, CancellationToken ct, string? checkpointToken = null)
        {
            await using var db = fixture.CreateContext();
            Assert.NotNull(await new ExecutionQueueService(db).UpdateOwnedProgressByInternalIdAsync(id, "vencimiento-asignado194", TimeSpan.FromMinutes(5),
                new(percent, current, total, message, checkpointToken), ct));
        }
    }
}
