using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Theory, InlineData(true, ""), InlineData(false, ""), InlineData(true, "noQuery"),
        InlineData(true, "actor"), InlineData(true, "identity"), InlineData(true, "lease"), InlineData(true, "audit"),
        InlineData(true, "cancel"), InlineData(true, "pause"), InlineData(true, "expired"), InlineData(true, "heartbeat")]
    public async Task ExternalRecoveryQueriesSqlAndPreservesTheFailedAttempt(bool present, string failure)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        if (!present) await db.Database.ExecuteSqlRawAsync("ALTER ROLE [rol_retorno] DROP MEMBER [cuenta_retorno];");
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        if (failure != "noQuery") db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = task.TechnicalPermissionId!.Value,
            OperationType = "Query", ExecutionMode = "Automatic" });
        task.Status = AccessRemediationStatuses.Failed; task.ErrorMessage = "Respuesta externa perdida";
        task.ResultSummary = "{\"externalMutationStarted\":true}";
        var original = await db.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId);
        original.Status = ExecutionQueueStatuses.Failed; original.ResultJson = task.ResultSummary;
        original.LockedUntil = null; original.LockedByWorkerName = ""; original.FinishedAt = DateTimeOffset.UtcNow;
        var resource = new ExecutionQueueItemResource { ExecutionQueueItemId = original.Id,
            ResourceKey = $"accounttechnicalconnection:{task.AccountTechnicalConnectionId}", IsPrimary = true };
        db.Add(resource);
        var user = new SysUser { Username = "recovery-administrator", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administración", IsActive = true };
        db.AddRange(user, role); await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        var history = JsonSerializer.Serialize(task);
        var actor = new ExternalRecoveryActor(user.PublicId);
        var queue = new ExecutionQueueService(db, actor, PartialUpdateSqlFixture.Audit(db));
        var service = new AccessRemediationObservationService(db, queue, PartialUpdateSqlFixture.Audit(db), actor);
        var request = new ResolveExternalOutcomeRequest(Convert.ToBase64String(original.RowVersion),
            "Se comprobó la finalización del ejecutor anterior", "Proceso anterior finalizado y conexión cerrada", true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.QueueExternalOutcomeRecoveryAsync(original.PublicId, request with { RemoteExecutionFinished = false }));
        await Assert.ThrowsAsync<SATAxis.Application.Common.ResourceVersionConflictException>(() => service.QueueExternalOutcomeRecoveryAsync(original.PublicId, request with { RowVersion = "AQ==" }));
        var queued = await service.QueueExternalOutcomeRecoveryAsync(original.PublicId, request);
        Assert.NotNull(queued); Assert.False(resource.IsDeleted);
        var claimed = (await queue.ClaimNextAsync("worker-recuperacion", TimeSpan.FromMinutes(5)))!;
        Assert.Equal(queued!.PublicId, claimed.PublicId);
        if (failure == "heartbeat")
        {
            // Igual que el handler real: conserva una entidad seguida mientras
            // otra conexión renueva la reserva/publica progreso del mismo intento.
            _ = await db.ExecutionQueueItems.SingleAsync(x => x.Id == claimed.Id);
            await using var progress = fixture.CreateContext();
            await progress.ExecutionQueueItems.Where(x => x.Id == claimed.Id).ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow).SetProperty(x => x.ProgressPercent, 15));
        }
        if (failure != "" && failure != "heartbeat")
        {
            if (failure == "actor") { (await db.SysUsers.SingleAsync(x => x.Id == user.Id)).IsActive = false; await db.SaveChangesAsync(); }
            if (failure == "identity")
            {
                (await db.AccountTechnicalConnections.SingleAsync(x => x.Id == task.AccountTechnicalConnectionId)).ExternalAccountId = "otra-identidad";
                await db.SaveChangesAsync();
            }
            if (failure == "lease")
            {
                var owner = await db.ExecutionQueueItems.SingleAsync(x => x.Id == claimed.Id);
                owner.LockedByWorkerName = "otro-worker"; await db.SaveChangesAsync();
            }
            if (failure is "cancel" or "pause" or "expired")
            {
                var owner = await db.ExecutionQueueItems.SingleAsync(x => x.Id == claimed.Id);
                owner.CancelRequested = failure == "cancel"; owner.PauseRequested = failure == "pause";
                if (failure == "expired") owner.LockedUntil = DateTimeOffset.UtcNow.AddSeconds(-1);
                await db.SaveChangesAsync();
            }
            if (failure == "audit") await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER sataxis.QaRejectRecoveryAudit ON sataxis.AuditLog AFTER INSERT AS BEGIN IF EXISTS(SELECT 1 FROM inserted WHERE Action='ExternalOutcomeReservationResolved') THROW 51000, N'Fallo de auditoría simulado', 1; END;");
            await Assert.ThrowsAnyAsync<Exception>(() => Service(db).ObserveAsync(claimed.Id, "worker-recuperacion"));
            db.ChangeTracker.Clear();
            Assert.False((await db.ExecutionQueueItemResources.SingleAsync(x => x.Id == resource.Id)).IsDeleted);
            Assert.Null(ExternalOutcomeRecoveryMetadata.Read((await db.ExecutionQueueItems.SingleAsync(x => x.Id == original.Id)).ResultJson, original.PublicId));
            Assert.Equal("Failed", (await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId)).Status);
            return;
        }
        var observation = await Service(db).ObserveAsync(claimed.Id, "worker-recuperacion");
        Assert.Equal("ExternalOutcomeRecovery", observation.Mode); Assert.Equal("Verified", observation.Status);
        // El cierre es atómico e idempotente frente al cierre posterior del dispatcher.
        Assert.Equal("Completed", (await queue.CompleteOwnedByInternalIdAsync(claimed.Id, "worker-recuperacion", new(true)))!.Status);
        db.ChangeTracker.Clear();
        var unchanged = await db.AccessRemediationTasks.AsNoTracking().SingleAsync(x => x.Id == seed.TaskId);
        Assert.Equal(history, JsonSerializer.Serialize(unchanged));
        var failed = await db.ExecutionQueueItems.SingleAsync(x => x.Id == original.Id);
        Assert.Equal("Failed", failed.Status);
        var proof = ExternalOutcomeRecoveryMetadata.Read(failed.ResultJson, original.PublicId)!;
        Assert.NotNull(proof); Assert.Equal(present, proof.ObservedPresent); Assert.Equal(user.PublicId, proof.ReviewedBySysUserId);
        Assert.True((await db.ExecutionQueueItemResources.IgnoreQueryFilters().SingleAsync(x => x.Id == resource.Id)).IsDeleted);
        Assert.NotNull(AccessRemediationExecutionPolicy.GetRetryBlockReason(failed.JobType, failed.Status, failed.Attempts, failed.ErrorMessage, failed.ResultJson));
        await Assert.ThrowsAsync<InvalidOperationException>(() => queue.RetryByInternalIdAsync(failed.Id));
        Assert.Single(await db.AuditLogs.Where(x => x.Action == "ExternalOutcomeReservationResolved").ToListAsync());
        await using var sql = new Microsoft.Data.SqlClient.SqlConnection(db.Database.GetConnectionString()); await sql.OpenAsync();
        await using var command = new Microsoft.Data.SqlClient.SqlCommand("SELECT IS_ROLEMEMBER('rol_retorno', 'cuenta_retorno')", sql);
        Assert.Equal(present ? 1 : 0, Convert.ToInt32(await command.ExecuteScalarAsync()));
    }

    private sealed class ExternalRecoveryActor(Guid id) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => id; public string Username => "recovery-administrator";
        public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator];
        public string IpAddress => ""; public string UserAgent => "Prueba de reserva"; public string CorrelationId => "recovery";
        public string RequestPath => ""; public string HttpMethod => "";
    }
}
