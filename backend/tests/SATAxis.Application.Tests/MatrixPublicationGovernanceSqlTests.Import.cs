using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Matrices;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class MatrixPublicationGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ImportedDraftsKeepTheirHeaderAndPublishedBaselineAndRollBackTheirEntireCommitOnAuditFailure()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedPublishedAsync(db); var service = Service(db, seed.Requester);
        await service.CreateVersionAsync(seed.Matrix.PublicId, "Cabecera a conservar");
        var header = await new SATAxis.Infrastructure.Operations.MatrixPublicBoundaryService(db).ToMatrixResponseAsync(seed.Matrix);
        await service.UpdateDefinitionAsync(seed.Matrix.PublicId, WithName(header, "Borrador importado"));
        var previousCurrentId = seed.Matrix.CurrentVersionId;
        var batch = new MatrixImportBatch { ImportNumber = "IMPORTAR", MatrixGroupId = seed.Matrix.MatrixGroupId, MatrixId = seed.Matrix.Id,
            FileName = "matriz.csv", Status = MatrixImportStatuses.ReadyToCommit, TotalRows = 1 };
        db.Add(batch); await db.SaveChangesAsync();
        db.Add(new MatrixImportRow { BatchId = batch.Id, RowNumber = 1, RawJson = "{\"legajo\":\"PRUEBA\"}" }); await db.SaveChangesAsync();
        var auditCount = await db.AuditLogs.CountAsync();
        var failing = new MatrixImportService(db, new PublicationAudit(action => action == "MatrixImportCommitted"
            ? throw new InvalidOperationException("Fallo simulado de auditoría de importación.") : Task.CompletedTask), new Actor(seed.Requester));
        await Assert.ThrowsAsync<InvalidOperationException>(() => failing.CommitAsync(batch.PublicId));
        await using (var verify = fixture.CreateContext())
        {
            Assert.Equal(2, await verify.SecurityMatrixVersions.CountAsync()); Assert.Equal(1, await verify.SecurityMatrixRows.CountAsync());
            Assert.Empty(await verify.MatrixImportCommits.ToArrayAsync()); Assert.Empty(await verify.MatrixImportChanges.ToArrayAsync());
            var unchanged = await verify.SecurityMatrices.SingleAsync(); Assert.True(unchanged.IsBaseline);
            Assert.Equal(previousCurrentId, unchanged.CurrentVersionId); Assert.Equal(seed.Version.Id, unchanged.PublishedVersionId);
            Assert.Null((await verify.MatrixImportBatches.SingleAsync()).CreatedVersionId); Assert.Equal(auditCount, await verify.AuditLogs.CountAsync());
            var failedFacts = await verify.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceType == nameof(SecurityMatrix)
                && x.Title.StartsWith("Importación de Matriz ")).ToArrayAsync();
            Assert.Equal(2, failedFacts.Length); Assert.Single(failedFacts, x => x.Kind == "ProcessResult" && x.Severity == "Error");
        }
        var imports = new MatrixImportService(db, PartialUpdateSqlFixture.Audit(db), new Actor(seed.Requester));
        var result = await imports.CommitAsync(batch.PublicId); Assert.NotNull(result);
        Assert.NotNull(await imports.CommitAsync(batch.PublicId));
        await using var committed = fixture.CreateContext(); var matrix = await committed.SecurityMatrices.SingleAsync();
        Assert.Equal("Vigente", matrix.Name); Assert.True(matrix.IsBaseline); Assert.Equal(seed.Version.Id, matrix.PublishedVersionId);
        Assert.Equal(SecurityMatrixStatuses.Loaded, matrix.Status);
        var loaded = await committed.SecurityMatrixVersions.SingleAsync(x => x.Id == matrix.CurrentVersionId);
        Assert.Equal("Borrador importado", JsonSerializer.Deserialize<SaveSecurityMatrixRequest>(loaded.DefinitionJson,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!.Name);
        Assert.Equal(SecurityMatrixVersionStatuses.Loaded, loaded.Status); Assert.Equal(3, await committed.SecurityMatrixVersions.CountAsync());
        Assert.Single(await committed.MatrixImportCommits.ToArrayAsync()); Assert.Single(await committed.MatrixImportChanges.ToArrayAsync());
        Assert.Empty(await committed.ExecutionQueueItems.ToArrayAsync());
        var importFacts = await committed.NotificationOccurrences.Where(x => x.SourceType == "Catalog" && x.ResourceType == nameof(SecurityMatrix)
            && x.Title.StartsWith("Importación de Matriz ")).ToArrayAsync();
        Assert.Equal(4, importFacts.Length); Assert.Single(importFacts, x => x.Kind == "ProcessResult" && x.Severity == "Success");
        Assert.DoesNotContain(importFacts, x => x.Summary.Contains("matriz.csv") || x.Summary.Contains("Fallo simulado"));
    }
}
