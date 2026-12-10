using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class MatrixPublicationGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImportAndPublicationSerializeAndFreezeOnlyTheWinningDraft(bool importFirst)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var seed = await SeedPublishedAsync(setup);
        var draft = await Service(setup, seed.Requester).CreateVersionAsync(seed.Matrix.PublicId, "Versión de revisión");
        var batch = await PrepareImportAsync(setup, seed.Matrix);

        await using var importer = fixture.CreateContext();
        await using var publisher = fixture.CreateContext();
        await importer.Database.OpenConnectionAsync();
        await publisher.Database.OpenConnectionAsync();
        // Ambas sesiones conocen el borrador inicial antes de esperar la reserva.
        foreach (var db in new[] { importer, publisher })
        {
            await db.SecurityMatrices.LoadAsync();
            await db.SecurityMatrixVersions.LoadAsync();
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = importFirst ? importer : publisher;
        var second = importFirst ? publisher : importer;
        var audit = new PublicationAudit(async action =>
        {
            if (action != (importFirst ? "MatrixImportCommitted" : "RequestMatrixVersionPublication")) return;
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
        });
        var imports = new MatrixImportService(importer, importFirst ? audit : PartialUpdateSqlFixture.Audit(importer), new Actor(seed.Requester));
        var publication = Service(publisher, seed.Requester, importFirst ? null : audit);
        async Task Import()
        {
            if (importFirst)
                Assert.NotNull(await imports.CommitAsync(batch.PublicId, ct));
            else
            {
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => imports.CommitAsync(batch.PublicId, ct));
                Assert.Contains("propuesta pendiente", error.Message);
            }
        }
        async Task Publish()
        {
            var response = await publication.SubmitForApprovalAsync(seed.Matrix.PublicId, ct, "Publicar revisión");
            Assert.Equal(UseCaseHttpStatus.Created, response.Status);
        }

        var winner = importFirst ? Import() : Publish();
        Task? follower = null;
        try
        {
            if (await Task.WhenAny(winner, entered.Task).WaitAsync(ct) == winner) await winner;
            Assert.True(entered.Task.IsCompletedSuccessfully);
            follower = importFirst ? Publish() : Import();
            await AssertWaitingForRegistrationAsync(fixture, first, second, follower, ct);
        }
        finally
        {
            release.TrySetResult();
            await Task.WhenAll(winner, follower ?? Task.CompletedTask);
        }

        await using var verify = fixture.CreateContext();
        var current = await verify.SecurityMatrices.SingleAsync();
        var pending = await verify.SecurityMatrixVersions.SingleAsync(x => x.Id == current.CurrentVersionId);
        var savedBatch = await verify.MatrixImportBatches.SingleAsync();
        var snapshot = await verify.AccessChangeEntitySnapshots.SingleAsync();
        var before = JsonSerializer.Deserialize<SecurityMatrixPublicationSnapshot>(snapshot.BeforeJson)!;
        var after = JsonSerializer.Deserialize<SecurityMatrixPublicationSnapshot>(snapshot.AfterJson)!;
        Assert.Equal(seed.Version.PublicId, before.VersionId);
        Assert.Equal(seed.Version.Id, current.PublishedVersionId);
        Assert.Equal(SecurityMatrixVersionStatuses.PendingApproval, pending.Status);
        Assert.Equal(pending.PublicId, after.VersionId);
        Assert.Equal(pending.Hash, after.ContentHash);
        Assert.Single(await verify.ExecutionQueueItems.ToListAsync());
        if (importFirst)
        {
            Assert.NotEqual(draft.Id, pending.PublicId);
            Assert.Equal(savedBatch.CreatedVersionId, pending.Id);
            Assert.Equal(1, pending.RowCount);
            Assert.NotNull(await imports.CommitAsync(batch.PublicId));
            Assert.Single(await verify.MatrixImportCommits.ToListAsync());
            Assert.Single(await verify.MatrixImportChanges.ToListAsync());
        }
        else
        {
            Assert.Equal(draft.Id, pending.PublicId);
            Assert.Equal(MatrixImportStatuses.ReadyToCommit, savedBatch.Status);
            Assert.Null(savedBatch.CreatedVersionId);
            Assert.Empty(await verify.MatrixImportCommits.ToListAsync());
            Assert.Empty(await verify.MatrixImportChanges.ToListAsync());
        }
        Assert.Equal(importFirst ? 3 : 2, await verify.SecurityMatrixVersions.CountAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PendingLocalHeaderRejectsImportWithoutConsumingItsBatch()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var seed = await SeedPublishedAsync(setup);
        var batch = await PrepareImportAsync(setup, seed.Matrix);
        var header = await new MatrixPublicBoundaryService(setup).ToMatrixResponseAsync(seed.Matrix);
        var pending = await Service(setup, seed.Requester).SaveLocalDefinitionAsync(header.Id,
            WithName(header, "Nombre en revisión"), Guid.NewGuid(), default);
        Assert.Equal(OperationStatus.Success, pending.Status);
        Assert.NotNull(pending.Value!.GovernedTask);
        await using var db = fixture.CreateContext();
        var imports = new MatrixImportService(db, PartialUpdateSqlFixture.Audit(db), new Actor(seed.Requester));
        var conflict = await Assert.ThrowsAsync<InvalidOperationException>(() => imports.CommitAsync(batch.PublicId));
        Assert.Contains("propuesta pendiente", conflict.Message);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal(ModelChangeRequestStatuses.PendingApproval, (await db.ModelChangeRequests.SingleAsync()).Status);
        Assert.Null((await db.MatrixImportBatches.SingleAsync()).CreatedVersionId);
        Assert.Equal(seed.Version.Id, (await db.SecurityMatrices.SingleAsync()).CurrentVersionId);
        Assert.Empty(await db.MatrixImportCommits.ToArrayAsync());
    }

    private static async Task AssertWaitingForRegistrationAsync(PartialUpdateSqlFixture fixture,
        SataxisDbContext first, SataxisDbContext second, Task follower, CancellationToken ct)
    {
        await using var observer = fixture.CreateContext();
        await observer.Database.OpenConnectionAsync(ct);
        await using var command = observer.Database.GetDbConnection().CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) FROM sys.dm_exec_requests
            WHERE session_id = @second AND blocking_session_id = @first AND wait_type LIKE 'LCK_M_%'
            """;
        command.Parameters.Add(new SqlParameter("@first", ((SqlConnection)first.Database.GetDbConnection()).ServerProcessId));
        command.Parameters.Add(new SqlParameter("@second", ((SqlConnection)second.Database.GetDbConnection()).ServerProcessId));
        while ((int)(await command.ExecuteScalarAsync(ct))! == 0)
        {
            if (follower.IsCompleted) await follower;
            Assert.False(follower.IsCompleted, "La segunda sesión no esperó a la primera.");
            await Task.Delay(20, ct);
        }
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcurrentImportsReuseTheSameBatchOrChainDistinctVersions(bool redelivery)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var setup = fixture.CreateContext();
        var seed = await SeedPublishedAsync(setup);
        var batch = await PrepareImportAsync(setup, seed.Matrix);
        var next = redelivery ? batch : await PrepareImportAsync(setup, seed.Matrix, "IMPORTAR-195-B");
        await using var first = fixture.CreateContext();
        await using var second = fixture.CreateContext();
        await first.Database.OpenConnectionAsync();
        await second.Database.OpenConnectionAsync();
        // La segunda sesión ya tiene tanto el lote como la versión inicial en su contexto.
        await second.SecurityMatrices.LoadAsync();
        await second.MatrixImportBatches.LoadAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var audit = new PublicationAudit(async action =>
        {
            if (action != "MatrixImportCommitted") return;
            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
        });
        var writer = new MatrixImportService(first, audit, new Actor(seed.Requester));
        var retry = new MatrixImportService(second, PartialUpdateSqlFixture.Audit(second), new Actor(seed.Requester));
        var winner = writer.CommitAsync(batch.PublicId, ct);
        Task<MatrixImportSummaryDto?>? follower = null;
        try
        {
            if (await Task.WhenAny(winner, entered.Task).WaitAsync(ct) == winner) await winner;
            Assert.True(entered.Task.IsCompletedSuccessfully);
            follower = retry.CommitAsync(next.PublicId, ct);
            await AssertWaitingForRegistrationAsync(fixture, first, second, follower, ct);
        }
        finally
        {
            release.TrySetResult();
            await Task.WhenAll(winner, follower ?? Task.CompletedTask);
        }
        Assert.NotNull(await winner);
        Assert.NotNull(await follower);
        await using var verify = fixture.CreateContext();
        var versions = await verify.SecurityMatrixVersions.OrderBy(x => x.VersionNumber).ToArrayAsync();
        var count = redelivery ? 1 : 2;
        Assert.Equal(count + 1, versions.Length);
        for (var i = 1; i < versions.Length; i++)
        {
            Assert.Equal(versions[i - 1].Id, versions[i].CreatedFromVersionId);
            Assert.Equal(i + 1, versions[i].VersionNumber);
        }
        Assert.Equal(count, await verify.MatrixImportCommits.CountAsync());
        Assert.Equal(count, await verify.MatrixImportChanges.CountAsync());
        var batches = await verify.MatrixImportBatches.ToArrayAsync();
        Assert.Equal(versions[1].Id, batches.Single(x => x.Id == batch.Id).CreatedVersionId);
        Assert.Equal(versions[^1].Id, batches.Single(x => x.Id == next.Id).CreatedVersionId);
        var matrix = await verify.SecurityMatrices.SingleAsync();
        Assert.Equal(versions[^1].Id, matrix.CurrentVersionId);
        Assert.Equal(seed.Version.Id, matrix.PublishedVersionId);
        Assert.True(matrix.IsBaseline);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PublicationProtectsTheSelectedOwnerButAllowsNotesAndIndependentDescriptions()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedPublishedAsync(db);
        var owner = new Person { EmployeeNumber = "P195-T", FirstName = "Titular", LastName = "Matriz" };
        var unrelated = new Person { EmployeeNumber = "P195-O", FirstName = "Otra", LastName = "Persona" };
        var platform = new TechnicalPlatform { Name = "Plataforma", Code = "P195", Status = "Active" };
        db.AddRange(owner, unrelated, platform);
        await db.SaveChangesAsync();
        seed.Matrix.OwnerPersonId = owner.Id;
        seed.Matrix.TechnicalPlatformId = platform.Id;
        await db.SaveChangesAsync();
        var service = Service(db, seed.Requester);
        await service.CreateVersionAsync(seed.Matrix.PublicId, "Con titular");
        var result = await service.SubmitForApprovalAsync(seed.Matrix.PublicId, operationReason: "Revisión de cabecera");
        Assert.Equal(UseCaseHttpStatus.Created, result.Status);
        var task = await db.ExecutionQueueItems.SingleAsync();
        await using var editor = fixture.CreateContext();
        await editor.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await editor.Database.BeginTransactionAsync();
            var conflict = await Assert.ThrowsAsync<ResourceVersionConflictException>(() =>
                ModelChangeAdmissionGuard.RequireWriteAsync(editor, nameof(Person), owner.Id, default));
            Assert.Equal(task.PublicId, conflict.Blocker?.Id);
            await ModelChangeAdmissionGuard.RequireWriteAsync(editor, nameof(Person), unrelated.Id, default);
            await ModelChangeAdmissionGuard.RequireWriteAsync(editor, nameof(Person), owner.Id, default,
                new UpdateIntent(["notes"], ["notes"]));
            await ModelChangeAdmissionGuard.RequireWriteAsync(editor, nameof(TechnicalPlatform), platform.Id, default,
                new UpdateIntent(["description"], ["description"]));
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() =>
                ModelChangeAdmissionGuard.RequireWriteAsync(editor, nameof(TechnicalPlatform), platform.Id, default));
        });
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PendingPublicationRejectsOwnerSubstitutionFromTheHeaderService()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedPublishedAsync(db);
        var owner = new Person { EmployeeNumber = "P195-1", FirstName = "Titular", LastName = "Original" };
        var replacement = new Person { EmployeeNumber = "P195-2", FirstName = "Titular", LastName = "Nuevo" };
        db.AddRange(owner, replacement);
        await db.SaveChangesAsync();
        seed.Matrix.OwnerPersonId = owner.Id;
        await db.SaveChangesAsync();
        var service = Service(db, seed.Requester);
        await service.CreateVersionAsync(seed.Matrix.PublicId, "Revisión de titular");
        var pending = await service.SubmitForApprovalAsync(seed.Matrix.PublicId, operationReason: "Aprobar con titular original");
        Assert.Equal(UseCaseHttpStatus.Created, pending.Status);

        await using var editor = fixture.CreateContext();
        var matrix = await editor.SecurityMatrices.AsNoTracking().SingleAsync(x => x.Id == seed.Matrix.Id);
        var value = await new MatrixPublicBoundaryService(editor).ToMatrixResponseAsync(matrix);
        var change = await Service(editor, seed.Requester).SaveLocalDefinitionAsync(value.Id, new PutSecurityMatrixRequest
        {
            RowVersion = value.RowVersion, Code = value.Code, Name = value.Name, Description = value.Description,
            MatrixType = value.MatrixType, TechnicalPlatformId = value.TechnicalPlatformId, BusinessApplicationId = value.BusinessApplicationId,
            OrganizationUnitId = value.OrganizationUnitId, OwnerPersonId = replacement.PublicId, EffectiveFrom = value.EffectiveFrom,
            EffectiveTo = value.EffectiveTo, Notes = value.Notes, OperationReason = "Sustituir titular durante la aprobación"
        }, Guid.NewGuid(), default);
        Assert.Equal(OperationStatus.Conflict, change.Status);
        Assert.Equal(owner.Id, (await editor.SecurityMatrices.AsNoTracking().SingleAsync(x => x.Id == matrix.Id)).OwnerPersonId);
        Assert.Empty(await editor.ModelChangeRequests.ToArrayAsync());
        Assert.Single(await editor.ExecutionQueueItems.ToArrayAsync());
    }

    private static async Task<MatrixImportBatch> PrepareImportAsync(SataxisDbContext db, SecurityMatrix matrix,
        string number = "IMPORTAR-195")
    {
        var batch = new MatrixImportBatch { ImportNumber = number, MatrixGroupId = matrix.MatrixGroupId,
            MatrixId = matrix.Id, FileName = "matriz.csv", Status = MatrixImportStatuses.ReadyToCommit, TotalRows = 1 };
        db.Add(batch);
        await db.SaveChangesAsync();
        db.Add(new MatrixImportRow { BatchId = batch.Id, RowNumber = 1, RawJson = """{"legajo":"PRUEBA"}""" });
        await db.SaveChangesAsync();
        return batch;
    }
}
