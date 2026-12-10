using System.Text;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class MatrixPublicationGovernanceSqlTests
{
    [Fact]
    public async Task ImportedValidityRemainsDraftAndPublishesOnlyAfterItsOwnApproval()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedPublishedAsync(db);
        var importer = new MatrixImportService(db, PartialUpdateSqlFixture.Audit(db), new Actor(seed.Requester));
        var upload = await importer.UploadAsync(new UploadMatrixImportRequest(seed.Matrix.PublicId, null, "vigencias.csv",
            Convert.ToBase64String(Encoding.UTF8.GetBytes("ExpectedAccessType,ValidFrom,ValidTo\r\nAllowed,2026-11-30T18:00:00-03:00,2026-12-01T00:00:00Z"))));
        Assert.Equal(MatrixImportStatuses.ReadyToCommit, (await importer.ValidateAsync(upload.BatchId))!.Status);
        var committed = await importer.CommitAsync(upload.BatchId); Assert.NotNull(committed);
        var version = await db.SecurityMatrixVersions.SingleAsync(x => x.Id == seed.Matrix.CurrentVersionId);
        var row = await db.SecurityMatrixRows.SingleAsync(x => x.SecurityMatrixVersionId == version.Id);
        Assert.Equal(DateTimeOffset.Parse("2026-11-30T21:00:00Z"), row.ValidFrom);
        Assert.Equal(DateTimeOffset.Parse("2026-12-01T00:00:00Z"), row.ValidTo);
        Assert.Equal(SecurityMatrixVersionStatuses.Loaded, version.Status);
        Assert.Equal(seed.Version.Id, seed.Matrix.PublishedVersionId); Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        await importer.CommitAsync(upload.BatchId); Assert.Equal(2, await db.SecurityMatrixVersions.CountAsync());
        var service = Service(db, seed.Requester);
        Assert.Equal(UseCaseHttpStatus.Created, (await service.SubmitForApprovalAsync(seed.Matrix.PublicId, operationReason: "Publicar matriz")).Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.ApplyPublishVersionByInternalIdAsync(seed.Matrix.Id, task.Id)).Status);
        await ApproveAsync(db, seed.Approver, task);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyPublishVersionByInternalIdAsync(seed.Matrix.Id, task.Id)).Status);
        await using var check = fixture.CreateContext();
        var effective = await check.SecurityMatrixRows.SingleAsync(x => x.SecurityMatrixVersionId == version.Id);
        Assert.Equal(row.ValidFrom, effective.ValidFrom); Assert.Equal(row.ValidTo, effective.ValidTo);
        Assert.Equal(version.Id, (await check.SecurityMatrices.SingleAsync()).PublishedVersionId);
        Assert.Empty(await check.AccessRemediationTasks.ToArrayAsync());
    }

    [Fact]
    public async Task InvalidImportValidityBlocksTheWholeCommitIncludingWhenValidationIsSkippedOrOutdated()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedPublishedAsync(db);
        var importer = new MatrixImportService(db, PartialUpdateSqlFixture.Audit(db), new Actor(seed.Requester));
        var upload = await importer.UploadAsync(new UploadMatrixImportRequest(seed.Matrix.PublicId, null, "invalida.csv",
            Convert.ToBase64String(Encoding.UTF8.GetBytes("ValidFrom,ValidTo\r\n2026-11-30T10:00:00Z,2026-12-01T10:00:00Z\r\n2026-11-30,2026-12-01T10:00:00Z"))));
        var blocked = await importer.CommitAsync(upload.BatchId);
        Assert.Equal(MatrixImportStatuses.ValidatedWithErrors, blocked!.Status);
        var batch = await db.MatrixImportBatches.SingleAsync(); Assert.Equal(1, batch.ErrorRows); Assert.Equal(1, batch.ValidRows);
        Assert.Contains("Fila 2", batch.Summary); Assert.Null(batch.CreatedVersionId);
        Assert.Single(await db.SecurityMatrixVersions.ToArrayAsync()); Assert.Single(await db.SecurityMatrixRows.ToArrayAsync());
        var invalid = await db.MatrixImportRows.SingleAsync(x => x.RowNumber == 2);
        invalid.RawJson = "{\"ValidFrom\":\"2026-11-30T10:00:00Z\",\"ValidTo\":\"2026-12-01T10:00:00Z\"}"; await db.SaveChangesAsync();
        Assert.Equal(MatrixImportStatuses.ReadyToCommit, (await importer.ValidateAsync(upload.BatchId))!.Status);
        invalid.RawJson = "{\"ValidTo\":\"sin zona ni hora\"}"; await db.SaveChangesAsync();
        Assert.Equal(MatrixImportStatuses.ValidatedWithErrors, (await importer.CommitAsync(upload.BatchId))!.Status);
        Assert.Equal(seed.Version.Id, seed.Matrix.PublishedVersionId); Assert.Equal(seed.Version.Id, seed.Matrix.CurrentVersionId);
        Assert.Empty(await db.MatrixImportCommits.ToArrayAsync()); Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await db.AuditLogs.Where(x => x.Action == "MatrixImportCommitted").ToArrayAsync());
        var repeated = await importer.UploadAsync(new UploadMatrixImportRequest(seed.Matrix.PublicId, null, "repetida.csv",
            Convert.ToBase64String(Encoding.UTF8.GetBytes("ValidTo,VALIDTO\r\n2026-12-01T10:00:00Z,"))));
        var repeatedBatch = await db.MatrixImportBatches.SingleAsync(x => x.PublicId == repeated.BatchId);
        Assert.Equal(MatrixImportStatuses.Uploaded, repeatedBatch.Status); Assert.Equal(1, repeatedBatch.WarningRows);
        Assert.Contains("repetida", Assert.Single(await importer.GetWarningsAsync(repeated.BatchId)).Message);
        Assert.Empty(await db.MatrixImportRows.Where(x => x.BatchId == repeatedBatch.Id).ToArrayAsync());
    }
}
