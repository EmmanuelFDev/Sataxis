using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit.Sdk;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [Theory]
    [InlineData("Corregida")] [InlineData("Reintento")] [InlineData("Auditoria")] [InlineData("Heartbeat")]
    public async Task ApprovedDiscoveredOwnershipContinuesAfterVerifiedConnectionMaintenance(string scenario)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var data = await SeedOwnershipAsync(db, seed, true);
        var service = OwnershipService(db, data.Requester);
        await service.PrepareAsync(seed.Run, [seed.Person], new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new SATAxis.Infrastructure.Operations.AccessChangeTaskApplicationService(db, new TestActor(data.Approver.PublicId))
            .ApproveAsync(task.PublicId, new("Se autorizó la misma titularidad"))).Status);
        task.Status = ExecutionQueueStatuses.Running; task.LockedByWorkerName = "worker-mantenimiento";
        task.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10); await db.SaveChangesAsync();
        var execution = await db.AccountDiscoveryExecutions.AsNoTracking().SingleAsync();
        var observation = await db.AccountDiscoveryObservations.AsNoTracking().SingleAsync();
        var originalExecution = JsonSerializer.Serialize(execution); var originalObservation = JsonSerializer.Serialize(observation);
        var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync();
        var workflows = JsonSerializer.Serialize(await db.ApprovalWorkflows.AsNoTracking().ToArrayAsync());
        var oldScope = execution.ExternalScope;
        if (scenario == "Reintento")
        {
            var unavailable = new SqlConnectionStringBuilder(db.Database.GetConnectionString()) { DataSource = "tcp:127.0.0.1,1", ConnectTimeout = 1 };
            await ChangeOwnershipConnectionAsync(db, unavailable.ConnectionString);
            await Assert.ThrowsAnyAsync<Exception>(() => service.ApplyOwnershipAsync(task.Id));
            await AssertOwnershipPendingAsync(fixture, data.Account.Id);
            task.Status = ExecutionQueueStatuses.Failed; task.FinishedAt = DateTimeOffset.UtcNow;
            task.ErrorMessage = "Conexión no disponible antes de aceptar la titularidad."; await db.SaveChangesAsync();
        }
        var corrected = new SqlConnectionStringBuilder(db.Database.GetConnectionString());
        corrected.DataSource = corrected.DataSource == "." ? "localhost" : ".";
        await ChangeOwnershipConnectionAsync(db, corrected.ConnectionString);
        if (scenario == "Reintento")
        {
            Assert.Equal(ExecutionQueueStatuses.Retry, (await new ExecutionQueueService(db).RetryByInternalIdAsync(task.Id))!.Status);
            task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        }
        if (scenario == "Auditoria")
        {
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => OwnershipService(db, data.Requester, new MaintenanceAuditFailure()).ApplyOwnershipAsync(task.Id));
            Assert.Equal("Fallo de auditoría de mantenimiento simulado.", failure.Message);
            await AssertOwnershipPendingAsync(fixture, data.Account.Id);
            await using var check = fixture.CreateContext(); Assert.Null((await check.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        }
        if (scenario == "Heartbeat")
            await SataxisEfTransaction.ExecuteAsync(db, async ct =>
            {
                await service.ApplyOwnershipAsync(task.Id, ct);
                await using var connection = new SqlConnection(db.Database.GetConnectionString()); await connection.OpenAsync(ct);
                await using var heartbeat = connection.CreateCommand(); heartbeat.CommandTimeout = 5;
                heartbeat.CommandText = "SET LOCK_TIMEOUT 3000; UPDATE sataxis.ExecutionQueueItem SET LastHeartbeatAt=SYSUTCDATETIME(), LockedUntil=DATEADD(minute,10,SYSUTCDATETIME()), ProgressPercent=61 WHERE Id=@id AND LockedByWorkerName=N'worker-mantenimiento' AND LockedUntil>SYSUTCDATETIME();";
                heartbeat.Parameters.AddWithValue("@id", task.Id);
                try { Assert.Equal(1, await heartbeat.ExecuteNonQueryAsync(ct)); }
                catch (SqlException error) { throw new XunitException($"La aplicación retuvo la reserva o el progreso: SQL {error.Number}."); }
            }, isolationLevel: IsolationLevel.Serializable);
        else await service.ApplyOwnershipAsync(task.Id);
        await service.ApplyOwnershipAsync(task.Id);
        await using var verify = fixture.CreateContext();
        Assert.Equal(seed.Person, (await verify.Accounts.SingleAsync()).PersonId);
        var link = await verify.AccountTechnicalConnections.SingleAsync();
        var currentSource = await new AccountDiscoverySourceReader(verify, new TestProtector()).LoadAsync(seed.Connector, default);
        Assert.Equal(currentSource.Identification.ExternalAccountScope, link.ExternalScope); Assert.NotEqual(oldScope, link.ExternalScope);
        Assert.Equal("1", link.ExternalAccountId);
        Assert.Equal(originalExecution, JsonSerializer.Serialize(await verify.AccountDiscoveryExecutions.AsNoTracking().SingleAsync()));
        Assert.Equal(originalObservation, JsonSerializer.Serialize(await verify.AccountDiscoveryObservations.AsNoTracking().SingleAsync()));
        var applied = await verify.AccessChangeEntitySnapshots.SingleAsync();
        Assert.Equal(snapshot.BeforeJson, applied.BeforeJson); Assert.Equal(snapshot.AfterJson, applied.AfterJson); Assert.NotNull(applied.AppliedAt);
        Assert.Equal(workflows, JsonSerializer.Serialize(await verify.ApprovalWorkflows.AsNoTracking().ToArrayAsync()));
        Assert.Single(await verify.ExecutionQueueItems.ToArrayAsync());
        Assert.Single(await verify.AuditLogs.Where(x => x.Action == "RevalidateDiscoveredOwnershipSource").ToArrayAsync());
        Assert.Empty(await verify.AccessRemediationTasks.ToArrayAsync()); Assert.Empty(await verify.ApplicationConnectorAccountRecipients.ToArrayAsync());
        if (scenario == "Heartbeat") Assert.Equal(61, (await verify.ExecutionQueueItems.SingleAsync()).ProgressPercent);
    }

    [Theory]
    [InlineData("Conexion")] [InlineData("Plataforma")] [InlineData("OtroOrigen")]
    public async Task ApprovedOwnershipMaintenanceDoesNotAuthorizeAnotherConnectionPlatformOrRepository(string change)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var data = await SeedOwnershipAsync(db, seed, true);
        var service = OwnershipService(db, data.Requester);
        await service.PrepareAsync(seed.Run, [seed.Person], new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        var task = await db.ExecutionQueueItems.SingleAsync();
        await new SATAxis.Infrastructure.Operations.AccessChangeTaskApplicationService(db, new TestActor(data.Approver.PublicId))
            .ApproveAsync(task.PublicId, new("Se autorizó la titularidad original"));
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        if (change == "Conexion")
        {
            var other = new TechnicalConnection { Code = "OTRA", Name = "Otra Conexión", Type = connector.TechnicalConnection.Type,
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId, ConfigurationJson = connector.TechnicalConnection.ConfigurationJson };
            db.Add(other); await db.SaveChangesAsync(); connector.TechnicalConnectionId = other.Id;
        }
        if (change == "Plataforma")
        {
            var other = new TechnicalPlatform { Code = "OTRA", Name = "Otra Plataforma" }; db.Add(other); await db.SaveChangesAsync();
            connector.TechnicalConnection.TechnicalPlatformId = other.Id;
            data.Account.TechnicalPlatformId = other.Id;
        }
        if (change == "OtroOrigen")
        {
            await db.Database.ExecuteSqlRawAsync("SELECT * INTO dbo.DiscoveryUsersOther FROM dbo.DiscoveryUsers;");
            connector.OperationalConfigurationJson = connector.OperationalConfigurationJson.Replace("\"accountTable\":\"DiscoveryUsers\"", "\"accountTable\":\"DiscoveryUsersOther\"");
        }
        if (change == "Conexion")
        {
            // La relación identificadora impide sustituir la Conexión incluso antes de aplicar la propuesta.
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
            db.ChangeTracker.Clear();
        }
        else
        {
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<AccountNamePolicyException>(() => service.ApplyOwnershipAsync(task.Id));
        }
        await AssertOwnershipPendingAsync(fixture, data.Account.Id);
        await using var verify = fixture.CreateContext(); Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Empty(await verify.AuditLogs.Where(x => x.Action == "RevalidateDiscoveredOwnershipSource").ToArrayAsync());
    }

    [Fact]
    public async Task ApprovedDiscoveredOwnershipWithoutObjectProofRequiresFreshIdentityReviewAfterSourceChange()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync(); var seed = await SeedAsync(fixture);
        await using var db = fixture.CreateContext(); var data = await SeedOwnershipAsync(db, seed, true);
        var connector = await db.Connectors.SingleAsync();
        var config = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(connector.OperationalConfigurationJson)!;
        config["accountSource"] = JsonSerializer.SerializeToElement("Custom");
        config["accountEnumerationQuery"] = JsonSerializer.SerializeToElement("SELECT Id AS ExternalAccountId, Username AS AccountName FROM dbo.DiscoveryUsers;");
        config["lookupByNameCommandTemplate"] = JsonSerializer.SerializeToElement("SELECT TOP(2) Id AS ExternalAccountId, Username AS ResolvedAccountName FROM dbo.DiscoveryUsers WHERE Username=@UserName;");
        config["lookupByExternalIdCommandTemplate"] = JsonSerializer.SerializeToElement("SELECT TOP(2) Id AS ExternalAccountId, Username AS ResolvedAccountName FROM dbo.DiscoveryUsers WHERE CONVERT(nvarchar(512),Id)=@ExternalAccountId;");
        connector.OperationalConfigurationJson = JsonSerializer.Serialize(config); await db.SaveChangesAsync();
        var service = OwnershipService(db, data.Requester);
        await service.PrepareAsync(seed.Run, [seed.Person], new Dictionary<long, IReadOnlyList<long>> { [seed.Connector] = [seed.Application] });
        var task = await db.ExecutionQueueItems.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await new SATAxis.Infrastructure.Operations.AccessChangeTaskApplicationService(db, new TestActor(data.Approver.PublicId))
            .ApproveAsync(task.PublicId, new("Se autorizó la titularidad original"))).Status);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var corrected = new SqlConnectionStringBuilder(db.Database.GetConnectionString());
        corrected.DataSource = corrected.DataSource == "." ? "localhost" : ".";
        await ChangeOwnershipConnectionAsync(db, corrected.ConnectionString);
        var failure = await Assert.ThrowsAsync<AccountNamePolicyException>(() => service.ApplyOwnershipAsync(task.Id));
        Assert.Contains("prueba de continuidad", failure.Message);
        await AssertOwnershipPendingAsync(fixture, data.Account.Id);
        await using var verify = fixture.CreateContext(); Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Equal("Approved", (await verify.ApprovalWorkflows.SingleAsync()).Status);
        Assert.Empty(await verify.AuditLogs.Where(x => x.Action == "RevalidateDiscoveredOwnershipSource").ToArrayAsync());
    }

    private static async Task ChangeOwnershipConnectionAsync(SATAxis.Infrastructure.Data.SataxisDbContext db, string connectionString)
    {
        var connection = await db.TechnicalConnections.SingleAsync();
        // Simula el resultado efectivo de un mantenimiento autorizado. La prueba sólo usa su base aislada.
        connection.ConfigurationJson = JsonSerializer.Serialize(new { connectionString }); await db.SaveChangesAsync();
    }

    private sealed class MaintenanceAuditFailure : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => action == "RevalidateDiscoveredOwnershipSource"
                ? throw new InvalidOperationException("Fallo de auditoría de mantenimiento simulado.") : Task.CompletedTask;
    }
}
