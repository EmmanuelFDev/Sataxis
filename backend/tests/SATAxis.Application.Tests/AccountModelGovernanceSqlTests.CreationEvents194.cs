using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed partial class AccountModelGovernanceSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task LogicalAccountPlanHasOneNoticeForItsCommandAndWaitsForItsOwnAccesses(bool queued)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var seed = fixture.CreateContext(); var creation = await CreationSeedAsync(seed, false);
        if (!queued)
        {
            var policy = await seed.ActionGovernancePolicies.SingleAsync(row => row.EntityType == nameof(Account) && row.OperationType == ExecutionOperationTypes.Create);
            policy.ExecutionMode = ActionExecutionModes.Immediate; await seed.SaveChangesAsync();
        }
        seed.Add(new SysUser { Username = "titular-del-plan", PersonId = creation.Person.Id, IsActive = true }); await seed.SaveChangesAsync();
        await using var db = new SataxisDbContext(fixture.Options, new Actor(creation.Data.Requester));
        var model = Model(db, creation.Data.Requester);
        var requested = await model.CreateAccountsByConnectorAsync(creation.Person.PublicId, creation.Request);
        Assert.Equal(UseCaseHttpStatus.Ok, requested.Status);
        var root = await db.ExecutionQueueItems.SingleAsync(row => row.EntityType == nameof(Person) && row.EntityId == creation.Person.Id);
        if (queued)
        {
            Assert.False(await db.Accounts.AnyAsync(row => row.PersonId == creation.Person.Id));
            Assert.Empty(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog").ToArrayAsync());
            root.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            await model.ApplyCreationPlanByInternalIdAsync(root.Id); await model.ApplyCreationPlanByInternalIdAsync(root.Id);
            await FinishAccountNotice194Async(db, root);
        }
        else Assert.Equal(ExecutionQueueStatuses.Completed, root.Status);
        var account = await db.Accounts.SingleAsync(row => row.PersonId == creation.Person.Id);
        var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(row => row.ExecutionQueueItemId == root.Id);
        var frozen = PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson)!.PersonScopes[creation.Person.Id];
        Assert.Equal(new[] { account.Id }, frozen.AccountIds); Assert.NotEmpty(frozen.TechnicalRoleIds);
        var start = Assert.Single(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.Kind == "ProcessStarted").ToArrayAsync());
        Assert.Equal("Cuenta creada: revisión de accesos pendiente de completar", start.Title); Assert.Equal(creation.Person.PublicId, start.ResourceId);
        Assert.Empty(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.Kind == "ProcessResult").ToArrayAsync());
        var work = await db.AccessRemediationTasks.Where(row => row.AccountId == account.Id).OrderBy(row => row.Id).ToArrayAsync();
        Assert.NotEmpty(work); Assert.Contains(work, task => task.TechnicalRoleId.HasValue);
        foreach (var task in work)
        {
            Assert.True(await db.AccessRemediationTaskOrigins.AnyAsync(origin => origin.AccessRemediationTaskId == task.Id && origin.ExecutionQueueItemId == root.Id));
            Assert.Empty(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.Kind == "ProcessResult").ToArrayAsync());
            foreach (var job in await db.ExecutionQueueItems.Where(row => row.EntityType == nameof(AccessRemediationTask) && row.EntityId == task.Id).ToArrayAsync())
                await FinishAccountNotice194Async(db, job);
            task.Status = AccessRemediationStatuses.Verified; task.VerifiedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
        }
        var final = Assert.Single(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.Kind == "ProcessResult").ToArrayAsync());
        Assert.Contains(work, task => task.IsDryRunOnly);
        Assert.Equal("Cuenta creada: revisión de accesos finalizada con advertencias", final.Title);
        Assert.Equal("Warning", final.Severity);
        Assert.Equal(start.SourceId, final.SourceId); Assert.Equal(2, await db.UserNotifications.CountAsync(row => row.Occurrence.SourceType == "Catalog"));
        Assert.All(await db.UserNotifications.Where(row => row.Occurrence.SourceType == "Catalog").ToArrayAsync(),
            copy => Assert.Equal(creation.Data.Requester.Id, copy.RecipientSysUserId));
        Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.Kind == "ProcessResult" && row.SourceType == "Model");
    }
}
