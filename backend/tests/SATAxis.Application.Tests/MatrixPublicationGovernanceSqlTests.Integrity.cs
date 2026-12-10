using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class MatrixPublicationGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PublicationRejectsForgedApprovalWrongJobNonRunningTasksAndAlteredPayload()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedPublishedAsync(db); var service = Service(db, seed.Requester);
        await service.CreateVersionAsync(seed.Matrix.PublicId, "Revisar");
        Assert.Equal(UseCaseHttpStatus.Created, (await service.SubmitForApprovalAsync(seed.Matrix.PublicId, operationReason: "Publicar matriz")).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); var originalResult = task.ResultJson;
        foreach (var state in new[] { ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Failed, ExecutionQueueStatuses.Running })
        {
            task.Status = state; task.ResultJson = "{\"approved\":true}"; await db.SaveChangesAsync();
            Assert.Equal(UseCaseHttpStatus.Conflict, (await service.ApplyPublishVersionByInternalIdAsync(seed.Matrix.Id, task.Id)).Status);
        }
        task.Status = ExecutionQueueStatuses.Paused; task.ResultJson = originalResult; await db.SaveChangesAsync();
        await ApproveAsync(db, seed.Approver, task); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        task.JobType = ExecutionQueueTypes.FormalOrganizationLifecycle; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.ApplyPublishVersionByInternalIdAsync(seed.Matrix.Id, task.Id)).Status);
        task.JobType = ExecutionQueueTypes.OperationalCatalogLifecycle; var payload = task.PayloadJson;
        task.PayloadJson = payload.Replace("MatrixPublication", "OtroComando", StringComparison.Ordinal); await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.ApplyPublishVersionByInternalIdAsync(seed.Matrix.Id, task.Id)).Status);
        task.PayloadJson = payload; await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyPublishVersionByInternalIdAsync(seed.Matrix.Id, task.Id)).Status);
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.AuditLogs.Where(x => x.Action == "PublishMatrixVersion").ToArrayAsync());
        Assert.NotNull((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PublicationRollsBackItsBaselineHistoryAuditAndCheckpointWhileHeartbeatRemainsWritable()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedPublishedAsync(db); var service = Service(db, seed.Requester);
        var draft = await service.CreateVersionAsync(seed.Matrix.PublicId, "Publicación atómica");
        await service.SubmitForApprovalAsync(seed.Matrix.PublicId, operationReason: "Publicar matriz"); var task = await db.ExecutionQueueItems.SingleAsync();
        await ApproveAsync(db, seed.Approver, task); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var auditCount = await db.AuditLogs.CountAsync(); var heartbeatWritten = false;
        var failing = new PublicationAudit(async action =>
        {
            if (action != "PublishMatrixVersion") return;
            await using var connection = new SqlConnection(db.Database.GetConnectionString()); await connection.OpenAsync();
            await using var command = connection.CreateCommand(); command.CommandTimeout = 4;
            command.CommandText = "UPDATE [sataxis].[ExecutionQueueItem] SET [LastHeartbeatAt]=SYSUTCDATETIME(),[ProgressPercent]=29 WHERE [Id]=@id";
            command.Parameters.AddWithValue("@id", task.Id); Assert.Equal(1, await command.ExecuteNonQueryAsync()); heartbeatWritten = true;
            throw new InvalidOperationException("Fallo de auditoría simulado tras escribir la publicación.");
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, seed.Requester, failing).ApplyPublishVersionByInternalIdAsync(seed.Matrix.Id, task.Id));
        Assert.True(heartbeatWritten);
        await using (var verify = fixture.CreateContext())
        {
            var unchanged = await verify.SecurityMatrices.SingleAsync(); Assert.True(unchanged.IsBaseline); Assert.Equal(seed.Version.Id, unchanged.PublishedVersionId);
            Assert.Equal(SecurityMatrixVersionStatuses.Published, (await verify.SecurityMatrixVersions.SingleAsync(x => x.Id == seed.Version.Id)).Status);
            Assert.Equal(SecurityMatrixVersionStatuses.Approved, (await verify.SecurityMatrixVersions.SingleAsync(x => x.PublicId == draft.Id)).Status);
            Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt); Assert.Equal(auditCount, await verify.AuditLogs.CountAsync());
            Assert.Equal(29, (await verify.ExecutionQueueItems.SingleAsync()).ProgressPercent);
        }
        Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, seed.Requester).ApplyPublishVersionByInternalIdAsync(seed.Matrix.Id, task.Id)).Status);
        await using var retried = fixture.CreateContext(); Assert.NotNull((await retried.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(1, await retried.AuditLogs.CountAsync(x => x.Action == "PublishMatrixVersion"));
    }

    private sealed class PublicationAudit(Func<string, Task> write) : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => write(action);
    }
}
