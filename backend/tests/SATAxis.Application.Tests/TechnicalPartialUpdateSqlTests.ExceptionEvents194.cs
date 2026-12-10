using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExceptionEvent194WaitsForItsRealReconciliationButNotItsFutureExpiry()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var permission = await setup.TechnicalPermissions.SingleAsync();
        var account = new Account { Username = "EV194-EX", PersonId = actors.Requester.PersonId,
            TechnicalPlatformId = await setup.TechnicalPlatforms.Select(x => x.Id).SingleAsync(), Status = "Active" };
        setup.Add(account); await setup.SaveChangesAsync();
        var deviation = new AccessDeviation { DeviationNumber = "EX194", PersonId = actors.Requester.PersonId, AccountId = account.Id,
            TechnicalPermissionId = permission.Id, DeviationType = AccessDeviationTypes.UnauthorizedAccess, Status = AccessDeviationStatuses.Open };
        setup.Add(deviation); await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var service = new AccessPolicyExceptionLifecycleService(db, new AccessChangeTaskApplicationService(db, new GovernanceActor(actors.Requester)), PartialUpdateSqlFixture.Audit(db));
        var response = await service.SaveAsync(null, new() { AccessDeviationId = deviation.Id, ExpiresAt = DateTimeOffset.UtcNow.AddDays(2),
            Justification = "Motivo privado EV194" }, operationReason: "Decisión privada EV194");
        Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); var exception = await db.AccessPolicyExceptions.SingleAsync();
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyChangeByInternalIdAsync(exception.Id, task.Id)).Status);
        var first = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        Assert.Equal("ProcessStarted", first.Kind); Assert.DoesNotContain("privado", first.Summary);
        var reconciliation = await db.ExecutionQueueItems.SingleAsync(x => x.ParentExecutionQueueItemId == task.Id);
        var expiry = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType.StartsWith("AccessPolicyExceptionExpiration:"));
        Assert.Null(expiry.ParentExecutionQueueItemId);
        task.Status = ExecutionQueueStatuses.Completed; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        Assert.Equal(1, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "Catalog"));
        reconciliation.Status = ExecutionQueueStatuses.Completed; reconciliation.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        Assert.Equal(2, await db.NotificationOccurrences.CountAsync(x => x.SourceType == "Catalog"));
        Assert.Equal(ExecutionQueueStatuses.Scheduled, expiry.Status);
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), x => x.SourceType == "Model" && x.Kind == "ProcessResult");
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExceptionExpiryEvent194PreservesItsActualBoundaryAndDoesNotAnnounceAnObsoleteDefinition()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await SeedAsync(fixture);
        await using var setup = fixture.CreateContext(); var actors = await TechnicalNoticeActors194Async(setup);
        var boundary = DateTimeOffset.UtcNow.AddMinutes(-1);
        var exception = new AccessPolicyException { Status = "Active", ExpiresAt = boundary, ApprovedBySysUserId = actors.Requester.Id,
            Justification = "Riesgo privado EV194" };
        setup.Add(exception); await setup.SaveChangesAsync();
        var type = $"AccessPolicyExceptionExpiration:{boundary.UtcTicks}";
        var task = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, EntityType = type, EntityId = exception.Id,
            RequestSource = "SATAxis.AccessPolicyException", OperationType = ExecutionOperationTypes.Reconcile, Status = ExecutionQueueStatuses.Running,
            RequestedBySysUserId = actors.Requester.Id, PayloadJson = System.Text.Json.JsonSerializer.Serialize(new { expirationAt = boundary.AddTicks(1) }),
            ResultJson = new PolicyAccessReconciliationCheckpoint(type, exception.Id, new Dictionary<long, PolicyAccessReconciliationScope>()).Write("{}") };
        setup.Add(task); await setup.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new GovernanceActor(actors.Requester));
        var impact = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, null!);
        var current = await db.AccessPolicyExceptions.SingleAsync(); current.ExpiresAt = boundary.AddDays(2); await db.SaveChangesAsync();
        await impact.BeginTemporalReconciliationNoticeByInternalIdAsync(task.Id);
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        current.ExpiresAt = boundary; await db.SaveChangesAsync();
        await impact.BeginTemporalReconciliationNoticeByInternalIdAsync(task.Id);
        await impact.BeginTemporalReconciliationNoticeByInternalIdAsync(task.Id);
        Assert.Empty(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        var finished = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
        finished.Status = ExecutionQueueStatuses.Completed; finished.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        var fact = Assert.Single(await db.NotificationOccurrences.Where(x => x.SourceType == "Catalog").ToArrayAsync());
        Assert.StartsWith("Vencimiento efectivo de ", fact.Title);
        Assert.DoesNotContain("Riesgo privado", fact.Summary);
        Assert.Equal(exception.PublicId, fact.ResourceId);
    }
}
