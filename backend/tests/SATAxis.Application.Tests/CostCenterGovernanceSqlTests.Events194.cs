using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class CostCenterGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CenterCatalogFactsHaveParityWithoutNotifyingItsSelectedPeople()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext(); var data = await SeedAsync(setup, false);
        setup.Add(new SysUser { Username = "afectado194", Email = "afectado@example.invalid", IsActive = true, PersonId = data.Person.Id });
        await setup.SaveChangesAsync();
        foreach (var queued in new[] { false, true })
        {
            await using var db = new SataxisDbContext(fixture.Options, new Actor(data.Requester));
            foreach (var policy in await db.ActionGovernancePolicies.ToArrayAsync())
                policy.ExecutionMode = queued ? ActionExecutionModes.Governed : ActionExecutionModes.Immediate;
            await db.SaveChangesAsync();
            var code = queued ? "CC194-COLA" : "CC194-DIRECTO";
            var service = Service(db, data);
            var create = new SaveCostCenterRequest(code, "Centro inicial", null, "Active", []);
            if (queued) await service.CreateAsync(create);
            else await service.CreateLocalAsync(create, Guid.NewGuid(), default);
            var resource = await db.CostCenters.SingleAsync(center => center.Code == code);
            if (queued)
            {
                Assert.False(await db.NotificationOccurrences.AnyAsync(notice => notice.ResourceId == resource.PublicId));
                await FinishCenterNoticeTaskAsync(db, data);
            }
            foreach (var field in new[] { "mixed", "activate", "personIds", "unchanged" })
            {
                resource = await db.CostCenters.SingleAsync(center => center.Code == code);
                var request = Request(data with { Type = resource }, field);
                var before = new PutCostCenterRequest { RowVersion = resource.RowVersion, Code = resource.Code,
                    Name = resource.Name, Status = resource.Status, PersonIds = await db.Persons
                        .Where(person => person.CostCenterId == resource.Id).Select(person => person.PublicId).ToArrayAsync() };
                var intent = PartialUpdateContract<PutCostCenterRequest>.Describe(before, request, new(JsonSerializerDefaults.Web));
                if (queued)
                {
                    await service.UpdateAsync(resource.PublicId, request, intent);
                    await FinishCenterNoticeTaskAsync(db, data);
                }
                else await service.UpdateLocalAsync(resource.PublicId, request, intent, Guid.NewGuid(), default);
            }
            resource = await db.CostCenters.SingleAsync(center => center.Code == code);
            var unchanged = Request(data with { Type = resource }, "unchanged");
            if (queued)
            {
                await service.UpdateAsync(resource.PublicId, unchanged, new([], []));
                Assert.True((int)(await Lifecycle(db, data).DeleteCostCenterAsync(resource.PublicId)).Status < 400);
                await FinishCenterNoticeTaskAsync(db, data);
            }
            else
            {
                await service.UpdateLocalAsync(resource.PublicId, unchanged, new([], []), Guid.NewGuid(), default);
                var audit = PartialUpdateSqlFixture.Audit(db);
                var tasks = new AccessChangeTaskApplicationService(db, new Actor(data.Requester), audit: audit);
                var lifecycle = new FormalOrganizationLifecycleService(db, audit, new RelationshipPublicBoundaryService(db), tasks);
                var deletion = await lifecycle.DeleteLocalCostCenterAsync(resource.PublicId, "Baja de prueba", Guid.NewGuid(), default);
                Assert.Equal(ModelChangeRequestStatuses.Applied, Assert.IsType<AccessChangeTaskDto>(deletion.Value).ApplicationStatus);
                Assert.False(await db.ExecutionQueueItems.AnyAsync(item => item.EntityId == resource.Id && item.EntityType == nameof(CostCenter)));
            }
            db.ChangeTracker.Clear();
            var facts = await db.NotificationOccurrences.Where(notice => notice.ResourceId == resource.PublicId && notice.Kind == "ProcessResult").ToArrayAsync();
            Assert.Equal(6, facts.Length);
            Assert.All(facts, fact => Assert.Equal(CatalogModelNotice.SourceType, fact.SourceType));
            var ids = facts.Select(fact => fact.Id).ToArray();
            var copies = await db.UserNotifications.Where(copy => ids.Contains(copy.NotificationOccurrenceId)).ToArrayAsync();
            Assert.Equal(6, copies.Length); Assert.All(copies, copy => Assert.Equal(data.Requester.Id, copy.RecipientSysUserId));
            Assert.False(await db.ExecutionQueueItems.AnyAsync(item => item.ParentExecutionQueueItemId.HasValue));
        }
    }

    private static async Task FinishCenterNoticeTaskAsync(SataxisDbContext db, Seeded data)
    {
        var task = await db.ExecutionQueueItems.SingleAsync(item => item.EntityType == nameof(CostCenter) && !item.FinishedAt.HasValue);
        await RunningAsync(db, task);
        if (task.OperationType == ExecutionOperationTypes.Delete)
            Assert.Equal(UseCaseHttpStatus.Ok, (await Lifecycle(db, data).ApplyDeleteCostCenterByInternalIdAsync(task.EntityId!.Value, task.Id)).Status);
        else await Service(db, data).ApplyByInternalTaskIdAsync(task.Id);
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(item => item.Id == task.Id);
        task.Status = "Completed"; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); db.ChangeTracker.Clear();
    }
}
