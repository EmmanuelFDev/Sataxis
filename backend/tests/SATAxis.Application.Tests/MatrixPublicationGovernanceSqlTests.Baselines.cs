using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class MatrixPublicationGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task CompetingPublicationsRespectTheBaselineScopeAcrossMatrixIds(bool otherPlatform, bool legacy)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedPublishedAsync(db);
        // El primer borrador ya no es base. No hay una fila previa que serialice las dos publicaciones.
        seed.Matrix.IsBaseline = false;
        await db.SaveChangesAsync();
        var platform = new TechnicalPlatform { Name = "Otra plataforma", Code = "OTRA", Status = "Active" };
        db.Add(platform);
        await db.SaveChangesAsync();
        var other = new SecurityMatrix
        {
            MatrixGroupId = seed.Matrix.MatrixGroupId, Code = "OTRA", Name = "Segunda matriz",
            MatrixType = seed.Matrix.MatrixType, Status = SecurityMatrixStatuses.Draft,
            TechnicalPlatformId = otherPlatform ? platform.Id : null
        };
        db.Add(other);
        await db.SaveChangesAsync();
        var service = Service(db, seed.Requester);
        await service.CreateVersionAsync(seed.Matrix.PublicId, "Primera");
        var draft = await service.CreateVersionAsync(other.PublicId, "Segunda");
        var first = await service.SubmitForApprovalAsync(seed.Matrix.PublicId, operationReason: "Publicar la primera");
        Assert.Equal(UseCaseHttpStatus.Created, first.Status);
        var blocker = await db.ExecutionQueueItems.SingleAsync();
        if (legacy)
        {
            ModelAdmissionSqlTestEvidence.RemoveAdmission(blocker);
            await db.SaveChangesAsync();
        }
        var notices = await db.NotificationOccurrences.CountAsync();
        await using var concurrent = fixture.CreateContext();
        var second = Service(concurrent, seed.Requester);
        if (otherPlatform)
        {
            var independent = await second.SubmitForApprovalAsync(other.PublicId, operationReason: "Otro alcance");
            Assert.Equal(UseCaseHttpStatus.Created, independent.Status);
            Assert.Equal(2, await db.ExecutionQueueItems.CountAsync());
            return;
        }
        var conflict = await Assert.ThrowsAsync<ResourceVersionConflictException>(() =>
            second.SubmitForApprovalAsync(other.PublicId, operationReason: "Reemplazar la misma línea base"));
        Assert.Equal("IncompatibleProposal", conflict.ConflictCause);
        Assert.Equal(blocker.PublicId, conflict.Blocker?.Id);
        Assert.Equal(blocker.Id, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync()).Id);
        Assert.Equal(notices, await db.NotificationOccurrences.CountAsync());
        Assert.Null((await db.SecurityMatrixVersions.AsNoTracking().SingleAsync(x => x.PublicId == draft.Id)).SubmittedAt);
        Assert.Equal(seed.Version.Id, (await db.SecurityMatrices.AsNoTracking().SingleAsync(x => x.Id == seed.Matrix.Id)).PublishedVersionId);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task PublicationProtectsTheDisplacedMatrixAndLeavesUnrelatedDraftsEditable(bool headerFirst, bool legacy)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedPublishedAsync(db);
        SecurityMatrix Draft(string code) => new()
        {
            MatrixGroupId = seed.Matrix.MatrixGroupId, Code = code, Name = code,
            MatrixType = seed.Matrix.MatrixType, Status = SecurityMatrixStatuses.Draft
        };
        var replacement = Draft("REEMPLAZO");
        var unrelated = Draft("BORRADOR");
        db.AddRange(replacement, unrelated);
        await db.SaveChangesAsync();
        var service = Service(db, seed.Requester);
        await service.CreateVersionAsync(replacement.PublicId, "Reemplazar vigente");
        var batch = await PrepareImportAsync(db, seed.Matrix);
        await using var second = fixture.CreateContext();
        if (headerFirst)
        {
            var header = await new MatrixPublicBoundaryService(db).ToMatrixResponseAsync(seed.Matrix);
            var pending = await service.SaveLocalDefinitionAsync(header.Id,
                WithName(header, "Nombre en revisión"), Guid.NewGuid(), default);
            Assert.Equal(OperationStatus.Success, pending.Status);
            var request = await db.ModelChangeRequests.SingleAsync();
            var error = await Assert.ThrowsAsync<ResourceVersionConflictException>(() => Service(second, seed.Requester)
                .SubmitForApprovalAsync(replacement.PublicId, operationReason: "Reemplazar"));
            Assert.Equal(request.PublicId, error.Blocker?.Id);
            Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
            return;
        }
        var publication = await service.SubmitForApprovalAsync(replacement.PublicId, operationReason: "Reemplazar");
        Assert.Equal(UseCaseHttpStatus.Created, publication.Status);
        var blocker = await db.ExecutionQueueItems.SingleAsync();
        if (legacy)
        {
            ModelAdmissionSqlTestEvidence.RemoveAdmission(blocker);
            await db.SaveChangesAsync();
        }
        var imports = new MatrixImportService(second, PartialUpdateSqlFixture.Audit(second), new Actor(seed.Requester));
        var conflict = await Assert.ThrowsAsync<ResourceVersionConflictException>(() => imports.CommitAsync(batch.PublicId));
        Assert.Equal(blocker.PublicId, conflict.Blocker?.Id);
        Assert.Null((await db.MatrixImportBatches.AsNoTracking().SingleAsync()).CreatedVersionId);
        Assert.Empty(await db.MatrixImportCommits.ToArrayAsync());
        var editor = Service(second, seed.Requester);
        var blocked = await Assert.ThrowsAsync<ResourceVersionConflictException>(() =>
            editor.CreateVersionAsync(seed.Matrix.PublicId, "Cambiar la vigente"));
        Assert.Equal(blocker.PublicId, blocked.Blocker?.Id);
        var draft = await editor.CreateVersionAsync(unrelated.PublicId, "Cambiar borrador independiente");
        Assert.NotEqual(Guid.Empty, draft.Id);
        var original = await db.SecurityMatrices.AsNoTracking().SingleAsync(x => x.Id == seed.Matrix.Id);
        Assert.True(original.IsBaseline);
        Assert.Equal(seed.Version.Id, original.PublishedVersionId);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task HistoricalPublicationWaitsForAnEarlierDecisionEvenWithoutEntitySequence()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedPublishedAsync(db);
        var other = new SecurityMatrix
        {
            MatrixGroupId = seed.Matrix.MatrixGroupId, Code = "HISTORICA", Name = "Otra publicación",
            MatrixType = seed.Matrix.MatrixType, Status = SecurityMatrixStatuses.Draft
        };
        db.Add(other);
        await db.SaveChangesAsync();
        var service = Service(db, seed.Requester);
        await service.CreateVersionAsync(seed.Matrix.PublicId, "Primera propuesta");
        await service.CreateVersionAsync(other.PublicId, "Segunda propuesta");
        Assert.Equal(UseCaseHttpStatus.Created, (await service.SubmitForApprovalAsync(seed.Matrix.PublicId,
            operationReason: "Primera propuesta")).Status);
        var first = await db.ExecutionQueueItems.SingleAsync();
        var waiting = first.Status;
        // Reconstruir las dos fichas que admitía la versión anterior, sólo en la base aislada.
        first.Status = ExecutionQueueStatuses.Cancelled;
        ModelAdmissionSqlTestEvidence.RemoveAdmission(first);
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Created, (await service.SubmitForApprovalAsync(other.PublicId,
            operationReason: "Segunda propuesta")).Status);
        var second = await db.ExecutionQueueItems.SingleAsync(x => x.Id != first.Id);
        await ApproveAsync(db, seed.Approver, second);
        second.Status = ExecutionQueueStatuses.Running;
        first.Status = waiting;
        await db.SaveChangesAsync();

        var oldItem = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == second.Id);
        oldItem.EntitySequence = null;
        Assert.Equal(first.Id, (await ModelChangeAdmissionGuard.EarlierPublicationAsync(db, oldItem, default))?.Id);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.ApplyPublishVersionByInternalIdAsync(other.Id, second.Id)).Status);
        Assert.True((await db.SecurityMatrices.AsNoTracking().SingleAsync(x => x.Id == seed.Matrix.Id)).IsBaseline);
        Assert.Null((await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == second.Id)).AppliedAt);

        first.Status = ExecutionQueueStatuses.Failed;
        await db.SaveChangesAsync();
        Assert.Equal(first.Id, (await ModelChangeAdmissionGuard.EarlierPublicationAsync(db, oldItem, default))?.Id);
        first.Status = ExecutionQueueStatuses.Cancelled;
        await db.SaveChangesAsync();
        Assert.Null(await ModelChangeAdmissionGuard.EarlierPublicationAsync(db, oldItem, default));
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyPublishVersionByInternalIdAsync(other.Id, second.Id)).Status);
        Assert.True((await db.SecurityMatrices.AsNoTracking().SingleAsync(x => x.Id == other.Id)).IsBaseline);
        Assert.False((await db.SecurityMatrices.AsNoTracking().SingleAsync(x => x.Id == seed.Matrix.Id)).IsBaseline);
    }
}
