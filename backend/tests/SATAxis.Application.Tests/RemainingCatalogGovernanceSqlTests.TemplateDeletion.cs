using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class RemainingCatalogGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true), InlineData(false)]
    public async Task TemplateDeletionWaitsForItsOwnApprovalAndRetiresFieldsOnlyWhenApproved(bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _, _) = await SeedAsync(db);
        var service = Templates(db, requester);
        var created = await service.SaveDefinitionAsync(null, new("RETIRO", "Plantilla", "Detalle", "ByUser", null, null)
            { Fields = [new("cuenta", "Cuenta", "Text", true, 1, "")], OperationReason = "Crear plantilla para probar su baja." });
        var creationTask = await TaskAsync(db, created.Value!.GovernedTask!);
        await ApproveAllAsync(db, approver, creationTask);
        await ApplyAsync(db, requester, creationTask);
        await CompleteAsync(db, creationTask);
        var template = await db.MatrixTemplates.SingleAsync(x => x.PublicId == created.Value.Id);
        var fieldId = (await db.MatrixTemplateFields.SingleAsync()).Id;
        Assert.Equal(UseCaseHttpStatus.Created, (await service.DeleteTemplateAsync(template.PublicId,
            operationReason: "Retirar la plantilla luego de revisar sus campos.")).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.OperationType == ExecutionOperationTypes.Delete);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
        Assert.Single(await db.UserNotifications.Where(x => x.RecipientSysUserId == approver.Id
            && x.Occurrence.SourceId == task.PublicId && x.Occurrence.ApprovalWorkflowId == flow.PublicId).ToArrayAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyDeleteTemplateByInternalIdAsync(template.Id, task.Id));
        Assert.False((await db.MatrixTemplateFields.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == fieldId)).IsDeleted);
        if (approve)
        {
            await ApproveAllAsync(db, approver, task);
            await ApplyAsync(db, requester, task);
            Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyDeleteTemplateByInternalIdAsync(template.Id, task.Id)).Status);
        }
        else
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver)
                .RejectAsync(task.PublicId, new("Se conserva la plantilla y todos sus campos", flow.PublicId))).Status);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApplyDeleteTemplateByInternalIdAsync(template.Id, task.Id));
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(approve, (await verify.MatrixTemplates.IgnoreQueryFilters().SingleAsync(x => x.Id == template.Id)).IsDeleted);
        Assert.Equal(approve, (await verify.MatrixTemplateFields.IgnoreQueryFilters().SingleAsync(x => x.Id == fieldId)).IsDeleted);
        Assert.Equal(approve, (await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt.HasValue);
        Assert.Equal(approve ? 1 : 0, await verify.AuditLogs.CountAsync(x => x.Action == "Delete" && x.TargetEntityType == nameof(MatrixTemplate)));
    }
}
