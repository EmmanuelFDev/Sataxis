using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class MatrixPublicationGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public async Task MatrixEffectiveCommandNotifiesItsOwnApproverAndPreservesTheBaselineUntilTheDecision(bool publication, bool approve)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var seed = await SeedPublishedAsync(db); var service = Service(db, seed.Requester); SecurityMatrixVersion? draft = null;
        if (publication)
        {
            draft = new() { SecurityMatrixId = seed.Matrix.Id, VersionNumber = 2, Status = SecurityMatrixVersionStatuses.Loaded, RowCount = 1 };
            db.Add(draft); await db.SaveChangesAsync(); seed.Matrix.CurrentVersionId = draft.Id;
            db.Add(new SecurityMatrixRow { SecurityMatrixVersionId = draft.Id, RowNumber = 1, ExpectedAccessType = "Allowed",
                MatrixPattern = "ByUser", DynamicValuesJson = "{}", Status = "Active" }); await db.SaveChangesAsync();
            Assert.Equal(UseCaseHttpStatus.Created, (await service.SubmitForApprovalAsync(seed.Matrix.PublicId, operationReason: "Publicar matriz")).Status);
        }
        else
        {
            var current = await new MatrixPublicBoundaryService(db).ToMatrixResponseAsync(seed.Matrix);
            var changed = await service.UpdateDefinitionAsync(seed.Matrix.PublicId, WithName(current, "Nombre aprobado"));
            Assert.NotNull(changed.Value!.GovernedTask);
        }
        var task = await db.ExecutionQueueItems.SingleAsync(); var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(nameof(SecurityMatrix), task.EntityType);
        Assert.Equal(publication ? ExecutionOperationTypes.PublishVersion : ExecutionOperationTypes.UpdateAttributes, task.OperationType);
        await CatalogCommandApprovalSqlAssertions.VerifyNoticeAsync(db, seed.Approver.Id, task.PublicId, flow.PublicId);
        async Task Apply()
        {
            if (publication)
            {
                var response = await service.ApplyPublishVersionByInternalIdAsync(seed.Matrix.Id, task.Id);
                if (response.Status != UseCaseHttpStatus.Ok) throw new InvalidOperationException("La publicación no fue autorizada.");
            }
            else await service.ApplyDefinitionByInternalTaskIdAsync(task.Id);
        }
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(Apply);
        await using (var pending = fixture.CreateContext())
        {
            var matrix = await pending.SecurityMatrices.SingleAsync(); Assert.Equal("Vigente", matrix.Name);
            Assert.True(matrix.IsBaseline); Assert.Equal(seed.Version.Id, matrix.PublishedVersionId);
        }
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Paused; await db.SaveChangesAsync();
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(seed.Approver));
        Assert.Equal(UseCaseHttpStatus.Ok, (approve ? await decisions.ApproveAsync(task.PublicId, new("Cambio revisado", flow.PublicId))
            : await decisions.RejectAsync(task.PublicId, new("Conservar la versión vigente", flow.PublicId))).Status);
        db.ChangeTracker.Clear(); task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        if (approve) await Apply(); else await Assert.ThrowsAsync<InvalidOperationException>(Apply);
        await using var verify = fixture.CreateContext(); var saved = await verify.SecurityMatrices.SingleAsync();
        var evidence = await verify.AccessChangeEntitySnapshots.SingleAsync(); Assert.Equal(approve, evidence.AppliedAt.HasValue);
        Assert.True(saved.IsBaseline); Assert.Equal(approve && publication ? draft!.Id : seed.Version.Id, saved.PublishedVersionId);
        Assert.Equal(approve && !publication ? "Nombre aprobado" : "Vigente", saved.Name);
        Assert.Equal(publication ? 2 : 1, await verify.SecurityMatrixVersions.CountAsync());
        Assert.Equal(publication ? 2 : 1, await verify.SecurityMatrixRows.CountAsync());
        if (!approve) return;
        var version = saved.RowVersion.ToArray(); var audits = await verify.AuditLogs.CountAsync(); await Apply();
        await using var replay = fixture.CreateContext(); Assert.Equal(version, (await replay.SecurityMatrices.SingleAsync()).RowVersion);
        Assert.Equal(audits, await replay.AuditLogs.CountAsync()); Assert.Equal(evidence.AppliedAt, (await replay.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }
}
