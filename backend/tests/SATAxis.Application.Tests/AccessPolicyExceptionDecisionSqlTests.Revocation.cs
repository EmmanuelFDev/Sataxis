using System.Data;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed partial class AccessPolicyExceptionDecisionSqlTests
{
    private readonly ITestOutputHelper _output;
    public AccessPolicyExceptionDecisionSqlTests(ITestOutputHelper output) => _output = output;

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task ExceptionRevocationRejectsAChangedVersionOrAlteredPayload(bool payloadChange)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var (entity, task, user) = await PreparedRevocationAsync(db);
        await using (var concurrent = fixture.CreateContext())
        {
            if (payloadChange)
            {
                var row = await concurrent.ExecutionQueueItems.SingleAsync(); var payload = JsonNode.Parse(row.PayloadJson)!.AsObject();
                payload["dryRun"] = true; row.PayloadJson = payload.ToJsonString(); await concurrent.SaveChangesAsync();
            }
            else
            {
                var row = await concurrent.AccessPolicyExceptions.SingleAsync(); row.Justification = "Cambio concurrente"; await concurrent.SaveChangesAsync();
                row.Justification = "Conservar"; await concurrent.SaveChangesAsync();
            }
        }
        await Assert.ThrowsAnyAsync<Exception>(() => Service(db, user).ApplyRevokeByInternalIdAsync(entity.Id, task.Id));
        await using var verify = fixture.CreateContext(); Assert.Equal("Active", (await verify.AccessPolicyExceptions.SingleAsync()).Status);
        Assert.Equal("Conservar", (await verify.AccessPolicyExceptions.SingleAsync()).Justification);
        Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Empty(await verify.AuditLogs.Where(x => x.Action == "Revoke").ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExceptionRevocationRollsBackWithItsCheckpointAndAllowsWorkerProgressBeforeCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); await using var db = fixture.CreateContext();
        var (entity, task, user) = await PreparedRevocationAsync(db);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new AccessPolicyExceptionLifecycleService(db,
            new AccessChangeTaskApplicationService(db, new Actor(user)), new RevocationAuditFailure()).ApplyRevokeByInternalIdAsync(entity.Id, task.Id));
        await using (var rolledBack = fixture.CreateContext())
        {
            Assert.Equal("Active", (await rolledBack.AccessPolicyExceptions.SingleAsync()).Status);
            Assert.Null((await rolledBack.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
            Assert.Empty(await rolledBack.AuditLogs.Where(x => x.Action == "Revoke").ToArrayAsync());
        }
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, user).ApplyRevokeByInternalIdAsync(entity.Id, task.Id, ct)).Status);
            await using var runtime = fixture.CreateContext(); runtime.Database.SetCommandTimeout(5);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5)); var queue = new ExecutionQueueService(runtime);
            await queue.HeartbeatByInternalIdAsync(task.Id, "prueba-revocacion", TimeSpan.FromMinutes(10), timeout.Token);
            Assert.NotNull(await queue.UpdateOwnedProgressByInternalIdAsync(task.Id, "prueba-revocacion", TimeSpan.FromMinutes(10),
                new(72, 0, 1, "Revocación aplicada antes del commit"), timeout.Token));
        }, isolationLevel: IsolationLevel.Serializable);
        _output.WriteLine($"Revocación de excepción con reserva/progreso antes del commit: {elapsed.ElapsedMilliseconds} ms.");
        await using var verify = fixture.CreateContext(); var saved = await verify.AccessPolicyExceptions.SingleAsync();
        Assert.Equal("Revoked", saved.Status); var appliedAt = (await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt; Assert.NotNull(appliedAt);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Service(db, user).ApplyRevokeByInternalIdAsync(entity.Id, task.Id)).Status);
        await using var replay = fixture.CreateContext(); Assert.Equal(saved.RowVersion, (await replay.AccessPolicyExceptions.SingleAsync()).RowVersion);
        Assert.Equal(appliedAt, (await replay.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal(1, await replay.AuditLogs.CountAsync(x => x.Action == "Revoke"));
    }

    private static async Task<(AccessPolicyException Entity, ExecutionQueueItem Task, SysUser User)> PreparedRevocationAsync(SataxisDbContext db)
    {
        var user = new SysUser { Username = "autoriza", Email = "autoriza@example.invalid", DisplayName = "Autorizante", IsActive = true };
        db.AddRange(user, new SystemParameter { Key = "SystemTimeZoneId", Value = "UTC" }); await db.SaveChangesAsync();
        var entity = new AccessPolicyException { Justification = "Conservar", ExpiresAt = DateTimeOffset.UtcNow.AddDays(5), Status = "Active", ApprovedBySysUserId = user.Id };
        db.Add(entity); await db.SaveChangesAsync(); Assert.Equal(UseCaseHttpStatus.Created, (await Service(db, user).RevokeAsync(entity.PublicId, "Retiro de prueba")).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running;
        task.LockedByWorkerName = "prueba-revocacion"; task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10); await db.SaveChangesAsync();
        return (entity, task, user);
    }

    private sealed class RevocationAuditFailure : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null,
            object? newValues = null, string result = "Success", string justification = "", CancellationToken cancellationToken = default,
            string? module = null, string? category = null, string? severity = null, string? eventType = null,
            string? message = null, string? errorCode = null, string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo de auditoría simulado para comprobar el rollback de la revocación.");
    }
}
