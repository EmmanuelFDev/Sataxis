using Xunit;

using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class MatrixImportLifecycleTests
{

    [Fact]
    public async Task ImportUploadAndCancellationCaptureTheHumanReasonUnderRequiredMode()
    {
        await using var db = CreateDatabase();
        db.SystemParameters.Add(new SystemParameter { Key = GovernanceParameterKeys.OperationReasonMode, Value = "Required" });
        var group = new MatrixGroup { Code = "IMPORT-REASON", Name = "Importación con Motivo" };
        db.MatrixGroups.Add(group);
        await db.SaveChangesAsync();
        var matrix = new SecurityMatrix { MatrixGroupId = group.Id, Code = "IMPORT-REASON", Name = "Matriz" };
        db.SecurityMatrices.Add(matrix);
        await db.SaveChangesAsync();
        var audit = new RecordingAuditWriter();
        var service = new MatrixImportService(db, audit, new TestCurrentSysUserService());
        var upload = new UploadMatrixImportRequest(matrix.PublicId, null, "matrix.csv",
            Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("codigo,nombre\r\nA,Prueba")));

        await Assert.ThrowsAsync<ValidationException>(() => service.UploadAsync(upload));
        Assert.Empty(await db.MatrixImportBatches.ToArrayAsync());
        var saved = await service.UploadAsync(upload with { OperationReason = "A" });
        Assert.Contains(("MatrixImportUploaded", "A"), audit.Events);

        await Assert.ThrowsAsync<ValidationException>(() => service.CancelAsync(saved.BatchId));
        await service.CancelAsync(saved.BatchId, "B");
        Assert.Contains(("MatrixImportCancelled", "B"), audit.Events);
    }

    [Fact]
    public async Task MatrixImportInheritsTheGroupFromItsMatrix()
    {
        await using var db = CreateDatabase();
        var group = new MatrixGroup
        {
            Code = "IMPORTACIONES",
            Name = "Importaciones",
            Description = "Grupo de prueba"
        };
        db.MatrixGroups.Add(group);
        await db.SaveChangesAsync();
        var matrix = new SecurityMatrix
        {
            MatrixGroupId = group.Id,
            Code = "MATRIZ_IMPORTACION",
            Name = "Matriz de importación"
        };
        db.SecurityMatrices.Add(matrix);
        await db.SaveChangesAsync();
        var content = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("codigo,nombre\r\nA,Prueba"));
        var service = new MatrixImportService(db, new RecordingAuditWriter(), new TestCurrentSysUserService());

        var summary = await service.UploadAsync(new UploadMatrixImportRequest(
            matrix.PublicId,
            null,
            "matrix.csv",
            content));

        var batch = await db.MatrixImportBatches.SingleAsync(x => x.PublicId == summary.BatchId);
        Assert.Equal(group.Id, batch.MatrixGroupId);
        Assert.Null(typeof(UploadMatrixImportRequest).GetProperty("MatrixGroup"));
        Assert.Null(typeof(UploadMatrixImportRequest).GetProperty("FileType"));
        Assert.Null(typeof(UploadMatrixImportRequest).GetProperty("OperationMode"));
    }

    [Fact]
    public async Task MatrixImportTerminalStatesRejectFurtherMutations()
    {
        await using var db = CreateDatabase();
        var committed = NewBatch("IMP-COMMITTED", MatrixImportStatuses.Committed);
        var cancelled = NewBatch("IMP-CANCELLED", MatrixImportStatuses.Cancelled);
        db.MatrixImportBatches.AddRange(committed, cancelled);
        await db.SaveChangesAsync();

        var service = new MatrixImportService(db, new RecordingAuditWriter(), new TestCurrentSysUserService());
        var mapping = new MapMatrixFieldsRequest(new Dictionary<string, string>());

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.MapFieldsAsync(committed.PublicId, mapping));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ValidateAsync(committed.PublicId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CancelAsync(committed.PublicId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.MapFieldsAsync(cancelled.PublicId, mapping));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ValidateAsync(cancelled.PublicId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CommitAsync(cancelled.PublicId));

        Assert.True(await service.CancelAsync(cancelled.PublicId));
        Assert.Equal(MatrixImportStatuses.Committed, committed.Status);
        Assert.Equal(MatrixImportStatuses.Cancelled, cancelled.Status);
    }

    [Fact]
    public async Task CancellingMatrixImportPreservesRowsAndWritesAudit()
    {
        await using var db = CreateDatabase();
        var batch = NewBatch("IMP-PARSED", MatrixImportStatuses.Parsed);
        db.MatrixImportBatches.Add(batch);
        await db.SaveChangesAsync();
        var row = new MatrixImportRow
        {
            BatchId = batch.Id,
            RowNumber = 1,
            RawJson = "{\"codigo\":\"A\"}"
        };
        db.MatrixImportRows.Add(row);
        await db.SaveChangesAsync();
        db.MatrixImportWarnings.Add(new MatrixImportWarning
        {
            BatchId = batch.Id,
            Code = "TEST_WARNING",
            Message = "Advertencia de prueba"
        });
        await db.SaveChangesAsync();

        var audit = new RecordingAuditWriter();
        var service = new MatrixImportService(db, audit, new TestCurrentSysUserService());

        Assert.True(await service.CancelAsync(batch.PublicId));

        Assert.Equal(MatrixImportStatuses.Cancelled, batch.Status);
        Assert.Equal("Importación cancelada.", batch.Summary);
        Assert.Single(await db.MatrixImportRows.Where(row => row.BatchId == batch.Id).ToListAsync());
        Assert.Single(await db.MatrixImportWarnings.Where(warning => warning.BatchId == batch.Id).ToListAsync());
        Assert.Equal("MatrixImportCancelled", Assert.Single(audit.Actions));
    }

    [Fact]
    public async Task ConfirmingAnImportCannotReplaceTheVersionFrozenByAnActivePublication()
    {
        await using var db = CreateDatabase();
        var group = new MatrixGroup { Code = "G-PUBLICACION", Name = "Publicación" };
        var groupPublicId = group.PublicId;
        db.MatrixGroups.Add(group);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        group = await db.MatrixGroups.SingleAsync(x => x.PublicId == groupPublicId);
        var matrix = new SecurityMatrix
        {
            MatrixGroupId = group.Id,
            Code = "M-PUBLICACION",
            Name = "Matriz en publicación",
            Status = SecurityMatrixStatuses.PendingApproval
        };
        var matrixPublicId = matrix.PublicId;
        db.SecurityMatrices.Add(matrix);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        matrix = await db.SecurityMatrices.SingleAsync(x => x.PublicId == matrixPublicId);
        var batch = new MatrixImportBatch
        {
            ImportNumber = "IMP-PUBLICACION",
            MatrixGroupId = group.Id,
            MatrixId = matrix.Id,
            FileName = "matrix.csv",
            Status = MatrixImportStatuses.ReadyToCommit,
            Summary = "Lista para confirmar"
        };
        var batchPublicId = batch.PublicId;
        db.MatrixImportBatches.Add(batch);
        db.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            QueueName = ExecutionQueueNames.IamAccess,
            JobType = ExecutionQueueTypes.OperationalCatalogLifecycle,
            EntityType = ModelActionExecutionPolicies.SecurityMatrixEntityType,
            EntityId = matrix.Id,
            OperationType = ExecutionOperationTypes.PublishVersion,
            Status = ExecutionQueueStatuses.Paused,
            PayloadJson = "{}",
            ResultJson = "{}"
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        batch = await db.MatrixImportBatches.SingleAsync(x => x.PublicId == batchPublicId);
        matrix = await db.SecurityMatrices.SingleAsync(x => x.PublicId == matrixPublicId);
        db.MatrixImportRows.Add(new MatrixImportRow
        {
            BatchId = batch.Id,
            RowNumber = 1,
            RawJson = "{\"codigo\":\"A\"}"
        });
        await db.SaveChangesAsync();
        var service = new MatrixImportService(db, new RecordingAuditWriter(), new TestCurrentSysUserService());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CommitAsync(batch.PublicId));

        Assert.Contains("propuesta pendiente", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await db.SecurityMatrixVersions.ToListAsync());
    }

    private static MatrixImportBatch NewBatch(
        string importNumber,
        string status
    )
    {
        return new()
        {
            PublicId = Guid.NewGuid(),
            ImportNumber = importNumber,
            MatrixGroupId = 1,
            MatrixId = 1,
            FileName = "matrix.csv",
            Status = status,
            Summary = "Prueba"
        };
    }

    private static SataxisDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase($"matrix-import-lifecycle-{Guid.NewGuid():N}")
            .ConfigureWarnings(warnings => warnings.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SataxisDbContext(options);
    }

    private sealed class RecordingAuditWriter : IAuditWriter
    {
        public List<string> Actions { get; } = new();
        public List<(string Action, string Justification)> Events { get; } = new();

        public Task WriteAsync(
            string action,
            string targetEntityType,
            Guid? targetEntityPublicId,
            object? oldValues = null,
            object? newValues = null,
            string result = "Success",
            string justification = "",
            CancellationToken cancellationToken = default,
            string? module = null,
            string? category = null,
            string? severity = null,
            string? eventType = null,
            string? message = null,
            string? errorCode = null,
            string? source = null,
            Guid? sysUserPublicIdOverride = null,
            string? usernameOverride = null
        )
        {
            Actions.Add(action);
            Events.Add((action, justification));
            return Task.CompletedTask;
        }
    }

    private sealed class TestCurrentSysUserService : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "prueba-matrix";
        public IReadOnlyList<string> Roles => Array.Empty<string>();
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba automatizada";
        public string CorrelationId => "matrix-import-lifecycle-test";
        public string RequestPath => "/tests/matriximports";
        public string HttpMethod => "POST";
    }
}
