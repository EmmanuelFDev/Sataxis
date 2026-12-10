using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed class TaskReportReadTrackingSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ReadOnlyTaskWindowsDoNotRetainEntitiesOrDiscardAnExistingDraft()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var parameter = new SystemParameter { Key = "PRUEBA-LECTURA-SIN-SEGUIMIENTO", Value = "Guardado" };
        var tasks = Enumerable.Range(1, 130).Select(index => new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.RoleModelApplication, EntityType = nameof(TechnicalRole), EntityId = index,
            OperationType = ExecutionOperationTypes.UpdateAttributes, Status = ExecutionQueueStatuses.Completed,
            ProgressMessage = $"Operación {index:D3}", PayloadJson = "{}", ResultJson = "{}"
        }).ToArray();
        db.Add(parameter); db.AddRange(tasks); await db.SaveChangesAsync();
        db.AddRange(tasks.Select(task => new AccessChangeEntitySnapshot
        {
            ExecutionQueueItemId = task.Id, EntityType = task.EntityType, EntityId = task.EntityId!.Value,
            BeforeJson = "{\"name\":\"Anterior\"}", AfterJson = "{\"name\":\"Actual\"}", Status = "Applied"
        }));
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var draft = await db.SystemParameters.SingleAsync(value => value.Id == parameter.Id);
        draft.Value = "Borrador"; db.Entry(draft).State = EntityState.Modified;
        var service = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser());
        foreach (var ids in tasks.Select(task => task.Id).Chunk(100))
        {
            var page = await service.ListAsync(1, 100, null, "Completed", null,
                sortBy: "createdAt", sortDir: "desc", reportEntityIds: ids);
            Assert.Equal(ids.Length, page.Total);
            Assert.Equal(ids.Order(), page.Items.Select(row => row.InternalId).Order());
            Assert.DoesNotContain(db.ChangeTracker.Entries(), entry => entry.Entity is ExecutionQueueItem or AccessChangeEntitySnapshot);
        }
        foreach (var field in new[] { "createdAt", "identity", "status" })
        {
            var page = await service.ListAsync(2, 100, null, "Completed", null, sortBy: field, sortDir: "desc");
            Assert.Equal(130, page.Total); Assert.Equal(30, page.Items.Count);
            Assert.DoesNotContain(db.ChangeTracker.Entries(), entry => entry.Entity is ExecutionQueueItem or AccessChangeEntitySnapshot);
        }
        Assert.Same(draft, db.SystemParameters.Local.Single());
        Assert.Equal(EntityState.Modified, db.Entry(draft).State);
        Assert.Equal("Borrador", draft.Value);
        Assert.Equal("Guardado", await db.SystemParameters.AsNoTracking().Where(value => value.Id == parameter.Id)
            .Select(value => value.Value).SingleAsync());
    }
}
