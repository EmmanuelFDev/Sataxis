using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class MatrixPublicationGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RejectingPublicationPreservesTheBaselineAndTheEditableDraftAndItsReadableChangeReview()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedPublishedAsync(db); var service = Service(db, seed.Requester);
        await service.CreateVersionAsync(seed.Matrix.PublicId, "Borrador rechazable");
        var boundary = new MatrixPublicBoundaryService(db);
        await service.UpdateDefinitionAsync(seed.Matrix.PublicId, WithName(await boundary.ToMatrixResponseAsync(seed.Matrix), "Propuesta"));
        await service.SubmitForApprovalAsync(seed.Matrix.PublicId, operationReason: "Publicar matriz"); var task = await db.ExecutionQueueItems.SingleAsync();
        var tasks = new AccessChangeTaskApplicationService(db, new Actor(seed.Approver));
        var detail = await tasks.GetByIdAsync(task.PublicId);
        Assert.Contains(detail!.ChangeContext!.Changes, x => x.Field == "Nombre" && x.Before == "Vigente" && x.After == "Propuesta");
        Assert.Contains(detail.ChangeContext.Changes, x => x.Field == "Versión" && x.Before == "1" && x.After == "2");
        var workflow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await tasks.RejectAsync(task.PublicId, new("Corregir el borrador", workflow.PublicId))).Status);
        Assert.True(seed.Matrix.IsBaseline); Assert.Equal(seed.Version.Id, seed.Matrix.PublishedVersionId); Assert.Equal("Vigente", seed.Matrix.Name);
        var draft = await db.SecurityMatrixVersions.SingleAsync(x => x.Id == seed.Matrix.CurrentVersionId);
        Assert.Equal(SecurityMatrixVersionStatuses.Rejected, draft.Status);
        var editable = await boundary.ToMatrixResponseAsync(seed.Matrix); Assert.True(editable.EditingDraft); Assert.Equal("Propuesta", editable.Name);
        var corrected = await service.UpdateDefinitionAsync(seed.Matrix.PublicId, WithName(editable, "Propuesta corregida"));
        Assert.Equal(OperationStatus.Success, corrected.Status); Assert.Null(corrected.Value!.GovernedTask);
        Assert.Equal("Vigente", (await db.SecurityMatrices.AsNoTracking().SingleAsync()).Name);
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PublicationDetectsChangedEffectiveAttributesBaselineAndFrozenDraftRowsBeforeAnyWrite()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedPublishedAsync(db); var service = Service(db, seed.Requester);
        await service.CreateVersionAsync(seed.Matrix.PublicId, "Evidencia intacta");
        await service.SubmitForApprovalAsync(seed.Matrix.PublicId, operationReason: "Publicar matriz"); var task = await db.ExecutionQueueItems.SingleAsync();
        await ApproveAsync(db, seed.Approver, task); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var auditCount = await db.AuditLogs.CountAsync();
        await using (var other = fixture.CreateContext())
        {
            var matrix = await other.SecurityMatrices.SingleAsync(); matrix.Description = "Cambio ajeno"; await other.SaveChangesAsync();
        }
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.ApplyPublishVersionByInternalIdAsync(seed.Matrix.Id, task.Id)).Status);
        await using (var other = fixture.CreateContext())
        {
            var matrix = await other.SecurityMatrices.SingleAsync(); matrix.Description = "Conservar"; matrix.IsBaseline = false; await other.SaveChangesAsync();
        }
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.ApplyPublishVersionByInternalIdAsync(seed.Matrix.Id, task.Id)).Status);
        await using (var other = fixture.CreateContext())
        {
            var matrix = await other.SecurityMatrices.SingleAsync(); matrix.IsBaseline = true;
            other.Add(new SecurityMatrixRow { SecurityMatrixVersionId = matrix.CurrentVersionId!.Value, RowNumber = 1,
                ExpectedAccessType = "Allowed", MatrixPattern = "ByUser", DynamicValuesJson = "{}", Status = "Active" }); await other.SaveChangesAsync();
        }
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.ApplyPublishVersionByInternalIdAsync(seed.Matrix.Id, task.Id)).Status);
        await using var verify = fixture.CreateContext();
        Assert.Equal(auditCount, await verify.AuditLogs.CountAsync()); Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(seed.Version.Id, (await verify.SecurityMatrices.SingleAsync()).PublishedVersionId);
        Assert.Equal(SecurityMatrixVersionStatuses.Published, (await verify.SecurityMatrixVersions.SingleAsync(x => x.Id == seed.Version.Id)).Status);
    }
}
