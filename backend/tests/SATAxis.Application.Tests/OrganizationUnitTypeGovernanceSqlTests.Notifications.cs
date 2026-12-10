using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class OrganizationUnitTypeGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CatalogWithoutRequesterKeepsItsFactWithoutFallingBackToAdministrators()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await SeedAsync(db, false);
        await CatalogModelNotice.PublishAppliedAsync(db, await db.OrganizationUnitTypes.SingleAsync(),
            [ExecutionOperationTypes.Create], default);
        var fact = Assert.Single(await db.NotificationOccurrences.Where(notice => notice.SourceType == "Catalog").ToArrayAsync());
        Assert.Equal("ProcessResult", fact.Kind);
        Assert.Empty(await db.UserNotifications.Where(copy => copy.NotificationOccurrenceId == fact.Id).ToArrayAsync());
        Assert.True(await db.SysUsers.AnyAsync(user => user.IsActive));
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DirectModelChangeTypePublishesOneFactPerCommandAndKeepsFailedSubmissionsOut()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        Seeded data;
        await using (var setup = fixture.CreateContext())
        {
            data = await SeedAsync(setup, false);
            foreach (var policy in await setup.ActionGovernancePolicies.ToArrayAsync()) policy.ExecutionMode = ActionExecutionModes.Immediate;
            await setup.SaveChangesAsync();
        }
        await using (var db = new SataxisDbContext(fixture.Options, new Actor(data.Requester)))
        {
            var service = Service(db, data);
            var created = Assert.IsType<OrganizationUnitTypeResponse>((await service.CreateLocalAsync(
                new(null, "TIPO194", "Tipo directo", "", "Active", "Motivo interno del cambio"), Guid.NewGuid(), default)).Value);
            var update = new PutOrganizationUnitTypeRequest { RowVersion = created.RowVersion, Code = created.Code,
                Name = "Tipo directo actualizado", Description = created.Description, Status = created.Status };
            var saved = Assert.IsType<OrganizationUnitTypeResponse>((await service.SaveLocalAsync(created.Id, update, Guid.NewGuid(), default)).Value);
            foreach (var status in new[] { "Inactive", "Active" })
            {
                update = new PutOrganizationUnitTypeRequest { RowVersion = saved.RowVersion, Code = saved.Code,
                    Name = saved.Name, Description = saved.Description, Status = status };
                saved = Assert.IsType<OrganizationUnitTypeResponse>((await service.SaveLocalAsync(created.Id, update, Guid.NewGuid(), default)).Value);
            }
            await service.SaveLocalAsync(created.Id, PutOrganizationUnitTypeRequest.From(saved), Guid.NewGuid(), default); // Sin cambios.
            var lifecycle = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db),
                new RelationshipPublicBoundaryService(db), new AccessChangeTaskApplicationService(db, new Actor(data.Requester), audit: PartialUpdateSqlFixture.Audit(db)));
            Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.DeleteLocalOrganizationUnitTypeAsync(created.Id, null, Guid.NewGuid(), default)).Status);
            Assert.Equal(UseCaseHttpStatus.Ok, (await lifecycle.DeleteLocalOrganizationUnitTypeAsync(created.Id, null, Guid.NewGuid(), default)).Status);
            db.ChangeTracker.Clear();
            Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
            Assert.Equal(5, await db.NotificationOccurrences.CountAsync(notice => notice.SourceType == CatalogModelNotice.SourceType));
            var copies = await db.UserNotifications.Include(copy => copy.Occurrence)
                .Where(copy => copy.Occurrence.SourceType == CatalogModelNotice.SourceType).ToArrayAsync();
            Assert.Equal(5, copies.Length);
            Assert.All(copies, copy => Assert.Equal(data.Requester.Id, copy.RecipientSysUserId));
            Assert.Contains(copies, copy => copy.Occurrence.Reference == "Tipo directo");
            Assert.All(copies, copy => Assert.DoesNotContain("Motivo interno", copy.Occurrence.Summary));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, data, new FailingAudit())
                .CreateLocalAsync(new(null, "TIPO194-ROLLBACK", "Tipo descartado", "", "Active"), Guid.NewGuid(), default));
        }
        await using (var verify = fixture.CreateContext())
        {
            Assert.False(await verify.OrganizationUnitTypes.AnyAsync(type => type.Code == "TIPO194-ROLLBACK"));
            Assert.Equal(5, await verify.NotificationOccurrences.CountAsync(notice => notice.SourceType == CatalogModelNotice.SourceType));
            var userRoles = await verify.SysUserRoles.Where(link => link.SysUserId == data.Requester.Id).ToArrayAsync();
            verify.SysUserRoles.RemoveRange(userRoles); await verify.SaveChangesAsync(); verify.ChangeTracker.Clear();
            var copy = await verify.UserNotifications.Include(row => row.Occurrence)
                .OrderBy(row => row.Id).FirstAsync(row => row.Occurrence.SourceType == CatalogModelNotice.SourceType);
            var center = new UserNotificationCenterService(verify, new Actor(data.Requester));
            var detail = await center.DetailAsync(copy.PublicId, default);
            Assert.NotNull(detail); Assert.NotNull(detail.Resources);
            var context = Assert.IsType<SATAxis.Application.Notifications.NotificationContextDto>(detail.Context);
            Assert.True(context.IsPublicEventSnapshot); Assert.Empty(context.ResourceType);
            Assert.Equal(data.Requester.Username, context.TaskActors!.Requester!.Username);
            Assert.Equal("Crear", context.Operation);
            Assert.Equal(copy.Occurrence.Title, context.Event!.Operation);
            var name = Assert.Single(context.Changes, change => change.Field == "Nombre");
            Assert.Equal("Tipo directo", name.After);
            Assert.Empty(context.RequestReason); Assert.Empty(context.Observations); Assert.Null(context.PrimaryResource);
            Assert.DoesNotContain("Motivo interno", System.Text.Json.JsonSerializer.Serialize(context));
            Assert.Empty(detail.Resources); Assert.False(detail.CanOpenOrigin);
            Assert.Equal("Completed", detail.Notification.State!.Code);
            Assert.Null(await new UserNotificationCenterService(verify, new Actor(data.Approver)).DetailAsync(copy.PublicId, default));
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GovernedTypeCreationPublishesOnlyWhenAppliedAndDoesNotRepeatItsTaskResult()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var data = await SeedAsync(db, false);
        var service = Service(db, data);
        var pending = Assert.IsType<OrganizationUnitTypeResponse>((await service.CreateAsync(
            new(null, "TIPO194-COLA", "Tipo por tareas", "", "Active"))).Value);
        Assert.NotNull(pending.GovernedTask);
        Assert.Empty(await db.NotificationOccurrences.Where(notice => notice.SourceType == CatalogModelNotice.SourceType).ToArrayAsync());
        var task = await db.ExecutionQueueItems.SingleAsync();
        await RunningAsync(db, task);
        await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            await using var concurrent = fixture.CreateContext();
            await Service(concurrent, data).ApplyByInternalTaskIdAsync(task.Id);
        }));
        await service.ApplyByInternalTaskIdAsync(task.Id); // Checkpoint ya aplicado.
        db.ChangeTracker.Clear();
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = "Completed"; task.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var notice = Assert.Single(await db.NotificationOccurrences.Where(row => row.Kind == "ProcessResult").ToArrayAsync());
        Assert.Equal(CatalogModelNotice.SourceType, notice.SourceType); Assert.Equal(task.PublicId, notice.SourceId);
        var feedback = Assert.Single(await new UserNotificationCenterService(db, new Actor(data.Requester))
            .OperationResultsAsync(new() { TaskIds = [task.PublicId] }, default));
        Assert.Equal("Completed", feedback.Outcome); Assert.True(feedback.ModelApplied);
        var copy = await db.UserNotifications.SingleAsync(row => row.NotificationOccurrenceId == notice.Id);
        Assert.Equal(data.Requester.Id, copy.RecipientSysUserId);
        Assert.Equal(copy.PublicId, feedback.Notification.Id);
        var detail = await new UserNotificationCenterService(db, new Actor(data.Requester)).DetailAsync(copy.PublicId, default);
        Assert.NotNull(detail); Assert.NotNull(detail.Context); Assert.True(detail.CanOpenOrigin);
        Assert.False((await db.OrganizationUnitTypes.SingleAsync(type => type.PublicId == pending.Id)).CreationPending);
        Assert.False(await db.ExecutionQueueItems.AnyAsync(row => row.ParentExecutionQueueItemId == task.Id));
        copy.IsRead = true; copy.ReadAt = DateTimeOffset.UtcNow.AddDays(-181);
        var historical = await db.NotificationOccurrences.SingleAsync(row => row.Id == notice.Id);
        historical.OccurredAt = DateTimeOffset.UtcNow.AddDays(-181);
        await db.SaveChangesAsync();
        await new NotificationRetentionService(db).PurgeAsync(default); db.ChangeTracker.Clear();
        Assert.False(await db.UserNotifications.AnyAsync(row => row.NotificationOccurrenceId == notice.Id));
        Assert.True(await db.NotificationOccurrences.AnyAsync(row => row.Id == notice.Id));
        var finished = await db.ExecutionQueueItems.SingleAsync(row => row.Id == task.Id);
        finished.FinishedAt = DateTimeOffset.UtcNow.AddMinutes(1);
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Assert.Single(await db.NotificationOccurrences.Where(row => row.Kind == "ProcessResult").ToArrayAsync());
        Assert.False(await db.UserNotifications.AnyAsync(row => row.NotificationOccurrenceId == notice.Id));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task TypeHttpCommandNotifiesBothRequestsAndAppliesOnlyTheApprovedRetry()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var data = await SeedAsync(setup);
        await StartHttpAsync(fixture, data);
        fixture.SetRole(SysRoleCodes.SuperAdministrator);
        await CatalogCommandApprovalSqlAssertions.VerifyRejectedRetryAsync(fixture,
            () => fixture.Client.PatchAsJsonAsync($"/api/organizationunittypes/{data.Type.PublicId}",
                new { rowVersion = data.Type.RowVersion, operationReason = "Actualización solicitada", changes = new { name = "Nombre revisado" } }),
            db => db.OrganizationUnitTypes.AsNoTracking().Where(x => x.PublicId == data.Type.PublicId).Select(x => x.Name).SingleAsync(),
            async (db, id) => { await Service(db, data).ApplyByInternalTaskIdAsync(id); },
            new Actor(data.Approver), data.Approver.Id, "Nombre revisado");
    }
}
