using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessProcessGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ProcessCatalogFactsHaveParityForDirectAndQueuedCommands()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var data = await SeedAsync(setup, false);
        foreach (var queued in new[] { false, true })
        {
            await using var db = new SataxisDbContext(fixture.Options, new Actor(data.Requester));
            foreach (var policy in await db.ActionGovernancePolicies.ToArrayAsync())
                policy.ExecutionMode = queued ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate;
            await db.SaveChangesAsync();
            var code = queued ? "BP194-COLA" : "BP194-DIRECTO";
            var service = Service(db, data);
            var create = new SaveBusinessProcessRequest(null, code, "Proceso inicial", "", "Active");
            if (queued) await service.CreateAsync(create);
            else await service.CreateLocalAsync(create, Guid.NewGuid(), default);
            Task<UseCaseResponse> SaveAsync(Guid id, PutBusinessProcessRequest request) => queued
                ? service.SaveAsync(id, request)
                : service.SaveLocalAsync(id, request, Guid.NewGuid(), default);
            var resource = await db.BusinessProcesses.SingleAsync(process => process.Code == code);
            if (queued)
            {
                Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.ResourceId == resource.PublicId));
                await FinishProcessNoticeTaskAsync(db, data);
            }
            resource = await db.BusinessProcesses.SingleAsync(process => process.Code == code);
            var createdCopy = await db.UserNotifications.SingleAsync(x => x.Occurrence.ResourceId == resource.PublicId);
            var detail = await new UserNotificationCenterService(db, new Actor(data.Requester)).DetailAsync(createdCopy.PublicId, default);
            Assert.NotNull(detail);
            Assert.Contains(detail.Resources!, x => x.Kind == "businessProcess" && x.Id == resource.PublicId);
            Assert.Contains(detail.Notification.Event!.Facts, x => x.Label == "Tipo de recurso" && x.Value == "Proceso de negocio");
            Assert.Equal(queued ? "Finalización" : "Fecha del cambio", detail.Notification.EventDateLabel);
            await SaveAsync(resource.PublicId, Request(data with { Type = resource }, "mixed"));
            if (queued) await FinishProcessNoticeTaskAsync(db, data);
            resource = await db.BusinessProcesses.SingleAsync(process => process.Code == code);
            await SaveAsync(resource.PublicId, Request(data with { Type = resource }, "activate"));
            if (queued) await FinishProcessNoticeTaskAsync(db, data);
            resource = await db.BusinessProcesses.SingleAsync(process => process.Code == code);
            await SaveAsync(resource.PublicId, Request(data with { Type = resource }, "unchanged"));
            var tasks = new AccessChangeTaskApplicationService(db, new Actor(data.Requester), audit: PartialUpdateSqlFixture.Audit(db));
            var lifecycle = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), new RelationshipPublicBoundaryService(db), tasks);
            var deleted = queued ? await lifecycle.DeleteBusinessProcessAsync(resource.PublicId)
                : await lifecycle.DeleteLocalBusinessProcessAsync(resource.PublicId, null, Guid.NewGuid(), default);
            Assert.True((int)deleted.Status < 400);
            if (queued) await FinishProcessNoticeTaskAsync(db, data);
            db.ChangeTracker.Clear();
            var facts = await db.NotificationOccurrences.Where(notice => notice.ResourceId == resource.PublicId && notice.Kind == "ProcessResult").ToArrayAsync();
            Assert.Equal(4, facts.Length);
            Assert.All(facts, fact => Assert.Equal(CatalogModelNotice.SourceType, fact.SourceType));
            Assert.Contains(facts, fact => fact.Reference == "Proceso inicial");
            var ids = facts.Select(fact => fact.Id).ToArray();
            var copies = await db.UserNotifications.Where(copy => ids.Contains(copy.NotificationOccurrenceId)).ToArrayAsync();
            Assert.Equal(4, copies.Length); Assert.All(copies, copy => Assert.Equal(data.Requester.Id, copy.RecipientSysUserId));
            Assert.False(await db.ExecutionQueueItems.AnyAsync(item => item.ParentExecutionQueueItemId.HasValue));
        }
    }

    private static async Task FinishProcessNoticeTaskAsync(SataxisDbContext db, Seeded data)
    {
        var task = await db.ExecutionQueueItems.SingleAsync(item => item.EntityType == nameof(BusinessProcess) && !item.FinishedAt.HasValue);
        await RunningAsync(db, task);
        if (task.OperationType == ExecutionOperationTypes.Delete)
        {
            var lifecycle = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), new RelationshipPublicBoundaryService(db),
                new AccessChangeTaskApplicationService(db, new Actor(data.Requester)));
            Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.ApplyDeleteBusinessProcessByInternalIdAsync(task.EntityId!.Value, task.Id)).Status);
        }
        else await Service(db, data).ApplyByInternalTaskIdAsync(task.Id);
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(item => item.Id == task.Id);
        task.Status = "Completed"; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); db.ChangeTracker.Clear();
    }
}
