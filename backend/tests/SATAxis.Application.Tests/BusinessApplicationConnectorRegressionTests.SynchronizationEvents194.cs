using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationConnectorRegressionTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Account", false), InlineData("Account", true), InlineData("Person", false), InlineData("Person", true)]
    public async Task IndependentSynchronizationNoticesKeepTheirRequestedResourceAndWaitForEveryQuery(string entity, bool queued)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var connection = fixture.CreateContext();
        var (db, definition) = await CreateExternalResolutionTestContextAsync("CommandLine", "CommandLine", "consulta", connection.Database.GetConnectionString());
        await using (db)
        {
            var seed = await ManualSeedAsync(db, definition);
            if (!queued)
            {
                var policy = await db.ActionGovernancePolicies.SingleAsync(row => row.EntityType == entity && row.OperationType == ExecutionOperationTypes.SynchronizeAccess);
                policy.ExecutionMode = ActionExecutionModes.Immediate; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = [];
            }
            db.Add(new SysUser { Username = "titular-del-aviso", PersonId = seed.Person.Id, IsActive = true });
            await db.SaveChangesAsync();
            var service = ManualService(db, seed.Requester);
            if (entity == nameof(Person)) await service.RequestPersonSynchronizationAsync(seed.Person.PublicId, "Motivo privado de revisión", new("ConnectorApplications"));
            else await service.RequestAccountSynchronizationAsync(seed.Person.PublicId, seed.Accounts[0].PublicId, null, null, "Motivo privado de revisión");
            Assert.Empty(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog").ToArrayAsync());
            var root = await db.ExecutionQueueItems.SingleAsync();
            if (queued) await ManualApproveAsync(db, root, seed.Approver);
            else await DispatchManualSynchronizationAsync(db, root, seed.Requester);
            await service.ApplyByInternalTaskIdAsync(root.Id);
            await service.ApplyByInternalTaskIdAsync(root.Id);
            await CompleteSynchronizationNotice194Async(db, root);
            var start = Assert.Single(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.Kind == "ProcessStarted").ToArrayAsync());
            Assert.Equal(entity, start.ResourceType); Assert.Equal(root.PublicId, start.SourceId);
            Assert.Equal(entity == nameof(Person) ? seed.Person.PublicId : seed.Accounts[0].PublicId, start.ResourceId);
            Assert.Contains("Comenzó la sincronización de accesos", start.Summary); Assert.DoesNotContain("El cambio se aplicó", start.Summary);
            Assert.DoesNotContain("Motivo privado", start.Summary);
            var first = await db.UserNotifications.SingleAsync(row => row.NotificationOccurrenceId == start.Id);
            first.IsRead = true; first.ReadAt = DateTimeOffset.UtcNow; first.IsArchived = true; await db.SaveChangesAsync();
            var queries = await db.AccessRemediationTasks.OrderBy(row => row.Id).ToArrayAsync(); Assert.NotEmpty(queries);
            foreach (var query in queries)
            {
                Assert.Empty(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.Kind == "ProcessResult").ToArrayAsync());
                foreach (var job in await db.ExecutionQueueItems.Where(row => row.EntityType == nameof(AccessRemediationTask) && row.EntityId == query.Id).ToArrayAsync())
                    await CompleteSynchronizationNotice194Async(db, job);
                query.Status = AccessRemediationStatuses.Verified; query.VerifiedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync();
            }
            var final = Assert.Single(await db.NotificationOccurrences.Where(row => row.SourceType == "Catalog" && row.Kind == "ProcessResult").ToArrayAsync());
            Assert.Equal(start.SourceId, final.SourceId); Assert.Equal(start.ResourceId, final.ResourceId);
            Assert.Contains("La sincronización de accesos finalizó", final.Summary); Assert.DoesNotContain("El cambio del modelo se aplicó", final.Summary);
            Assert.Equal(2, await db.UserNotifications.CountAsync(row => row.Occurrence.SourceType == "Catalog"));
            Assert.All(await db.UserNotifications.Where(row => row.Occurrence.SourceType == "Catalog").ToArrayAsync(),
                copy => Assert.Equal(seed.Requester.Id, copy.RecipientSysUserId));
            var retained = await db.UserNotifications.AsNoTracking().SingleAsync(row => row.Id == first.Id);
            Assert.True(retained.IsRead); Assert.True(retained.IsArchived); Assert.Equal(first.ReadAt, retained.ReadAt);
            Assert.DoesNotContain(await db.NotificationOccurrences.ToArrayAsync(), row => row.Kind == "ProcessResult" && row.SourceType == "Model");
        }
    }

    private static async Task CompleteSynchronizationNotice194Async(SATAxis.Infrastructure.Data.SataxisDbContext db, ExecutionQueueItem task)
    { task.Status = ExecutionQueueStatuses.Completed; task.FinishedAt = DateTimeOffset.UtcNow; await db.SaveChangesAsync(); }
}
