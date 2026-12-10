using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Theory]
    [InlineData("")]
    [InlineData("heartbeat")]
    [InlineData("noQuery")]
    [InlineData("cancel")]
    [InlineData("pause")]
    [InlineData("expired")]
    [InlineData("lease")]
    [InlineData("audit")]
    public async Task ManualRecoveryPreservesNegativeHistoryAcrossObservationAndLeaseFailures(string failure)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var user = new SysUser { Username = "recovery-administrator", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administración", IsActive = true };
        db.AddRange(user, role);
        await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        task.Status = AccessRemediationStatuses.Failed;
        task.IsAutomatic = false;
        task.IsDryRunOnly = false;
        task.ExecutedAt = DateTimeOffset.UtcNow.AddMinutes(-2);
        task.VerifiedAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        task.VerifierSysUserId = user.Id;
        task.ResultSummary = "Verificación negativa: revocación no aplicada.";
        task.ErrorMessage = "Fallo histórico de verificación manual";
        task.Comment = "La ejecución manual terminó sin modificar el acceso.";
        task.EvidenceReference = "Comprobación manual original";
        if (failure != "noQuery")
            db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = task.TechnicalPermissionId!.Value,
                OperationType = "Query", ExecutionMode = "Automatic" });
        await db.SaveChangesAsync();
        static string History(AccessRemediationTask value) => JsonSerializer.Serialize(new {
            value.ResultSummary, value.ErrorMessage, value.Comment, value.EvidenceReference,
            value.ExecutedAt, value.VerifiedAt, value.VerifierSysUserId });
        var history = History(task);
        var actor = new ExternalRecoveryActor(user.PublicId);
        var queue = new ExecutionQueueService(db, actor, PartialUpdateSqlFixture.Audit(db));
        var service = new AccessRemediationObservationService(db, queue, PartialUpdateSqlFixture.Audit(db), actor);
        var queued = await service.QueueManualFailureRecoveryAsync(task.PublicId,
            new(true, "La ejecución manual terminó sin acciones en curso.", "Evidencia del operador"));
        var claimed = (await queue.ClaimNextAsync("worker-recuperacion", TimeSpan.FromMinutes(5)))!;
        Assert.Equal(queued!.PublicId, claimed.PublicId);
        // El contexto del handler ya sigue la fila; otra conexión publica la
        // renovación o el control antes del cierre, como en el fallo real.
        _ = await db.ExecutionQueueItems.SingleAsync(x => x.Id == claimed.Id);
        await using (var control = fixture.CreateContext())
        {
            var query = control.ExecutionQueueItems.Where(x => x.Id == claimed.Id);
            if (failure == "heartbeat") await query.ExecuteUpdateAsync(update => update
                .SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow).SetProperty(x => x.ProgressPercent, 15));
            if (failure == "cancel") await query.ExecuteUpdateAsync(update => update.SetProperty(x => x.CancelRequested, true));
            if (failure == "pause") await query.ExecuteUpdateAsync(update => update.SetProperty(x => x.PauseRequested, true));
            if (failure == "expired") await query.ExecuteUpdateAsync(update => update.SetProperty(x => x.LockedUntil, DateTimeOffset.UtcNow.AddSeconds(-1)));
            if (failure == "lease") await query.ExecuteUpdateAsync(update => update.SetProperty(x => x.LockedByWorkerName, "otro-worker"));
        }
        if (failure == "audit") await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER sataxis.QaRejectManualRecoveryAudit ON sataxis.AuditLog AFTER INSERT AS BEGIN IF EXISTS(SELECT 1 FROM inserted WHERE Action='RemediationManualFailureResolved') THROW 51000, N'Fallo de auditoría simulado', 1; END;");
        var succeeds = failure is "" or "heartbeat";
        if (succeeds)
        {
            var result = await Service(db).ObserveAsync(claimed.Id, "worker-recuperacion");
            Assert.Equal("ManualFailureRecovery", result.Mode);
            Assert.Equal("Verified", result.Status);
            Assert.True(Assert.Single(result.Operations).ObservedAccessPresent);
            Assert.Equal("Completed", (await queue.CompleteOwnedByInternalIdAsync(claimed.Id,
                "worker-recuperacion", new(true)))!.Status);
        }
        else if (failure == "noQuery")
        {
            var error = await Assert.ThrowsAsync<SataxisExecutionException>(() => Service(db).ObserveAsync(claimed.Id, "worker-recuperacion"));
            var classified = new ExecutionFailureClassifier().Classify(error);
            Assert.Equal("ACCESS_REMEDIATION_OBSERVATION_FAILED", classified.ErrorCode);
            Assert.False(classified.Retryable);
            var evidence = JsonSerializer.Deserialize<AccessRemediationObservationResult>(classified.ResultJson)!;
            Assert.Equal("ManualFailureRecovery", evidence.Mode);
            Assert.Equal("Failed", evidence.Status);
            Assert.All(evidence.Operations, operation => Assert.False(operation.Verified));
        }
        else await Assert.ThrowsAnyAsync<Exception>(() => Service(db).ObserveAsync(claimed.Id, "worker-recuperacion"));
        db.ChangeTracker.Clear();
        var finalTask = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        Assert.Equal(succeeds ? "Closed" : "Failed", finalTask.Status);
        Assert.Equal(history, History(finalTask));
        Assert.Equal(succeeds ? 1 : 0, await db.AuditLogs.CountAsync(x => x.Action == "RemediationManualFailureResolved"));
        Assert.Empty(await db.ExecutionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.AccessRemediationExecution).ToArrayAsync());
        await using var sql = new Microsoft.Data.SqlClient.SqlConnection(db.Database.GetConnectionString());
        await sql.OpenAsync();
        await using var command = new Microsoft.Data.SqlClient.SqlCommand("SELECT IS_ROLEMEMBER('rol_retorno', 'cuenta_retorno')", sql);
        Assert.Equal(1, Convert.ToInt32(await command.ExecuteScalarAsync()));
    }
}
