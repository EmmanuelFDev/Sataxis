using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Configuration;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class RemainingCatalogGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CombinedAdministrativeAuthenticationWaitsForProfileAndPurgesItsPrivateMaterialAfterApplyOrRejection()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var protector = new SecretProtector(); await using var db = new SataxisDbContext(fixture.Options, configurationSecrets: protector);
        var (requester, approver, _, _) = await SeedAsync(db);
        var hasher = new Pbkdf2PasswordHasher(); const string oldPassword = "Clave-ficticia-anterior-123!"; const string newPassword = "Clave-ficticia-nueva-456!";
        var target = new SysUser { Username = "cambio", Email = "cambio@example.invalid", DisplayName = "Anterior", IsActive = true,
            UserType = SysUserTypes.Internal, AuthenticationSource = SysAuthenticationSources.Internal,
            PasswordHash = hasher.HashPassword(oldPassword), PasswordMetadata = "PBKDF2-SHA256", FailedLoginAttempts = 3 };
        db.Add(target); await db.SaveChangesAsync(); var service = Users(db, requester);
        var original = (await service.GetSysUserAsync(target.PublicId))!;
        PutSysUserAuthenticationRequest Request(SysUserResponse current, string name) => new() { Username = current.Username, Email = current.Email, DisplayName = name,
            IsActive = current.IsActive, PersonId = current.PersonId, UserType = current.UserType, Password = newPassword, PasswordConfirmation = newPassword,
            RowVersion = current.RowVersion, SysGroupIds = current.SysGroupIds, SysRoleIds = current.SysRoleIds,
            SysGroupCollectionVersion = current.SysGroupCollectionVersion, SysRoleCollectionVersion = current.SysRoleCollectionVersion,
            OperationReason = "Actualizar autenticación administrativa." };
        var result = await service.UpdateSysUserAuthenticationAsync(original.Id, Request(original, "Nuevo"));
        Assert.True(result.Status == OperationStatus.Success, result.Error);
        var task = await TaskAsync(db, result.Value!.GovernedTask!); var snapshot = await db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id);
        Assert.Contains("protegido:", snapshot.ApplicationCheckpointJson!);
        foreach (var text in new[] { task.PayloadJson, snapshot.BeforeJson, snapshot.AfterJson, snapshot.ApplicationCheckpointJson! })
        { Assert.DoesNotContain(newPassword, text); Assert.DoesNotContain(target.PasswordHash, text); }
        Assert.True(hasher.VerifyPassword(oldPassword, (await db.SysUsers.AsNoTracking().SingleAsync(x => x.Id == target.Id)).PasswordHash));
        await ApproveAllAsync(db, approver, task); await ApplyAsync(db, requester, task); await CompleteAsync(db, task);
        await using (var verify = fixture.CreateContext())
        {
            var saved = await verify.SysUsers.SingleAsync(x => x.Id == target.Id); Assert.Equal("Nuevo", saved.DisplayName); Assert.Equal(0, saved.FailedLoginAttempts);
            Assert.True(hasher.VerifyPassword(newPassword, saved.PasswordHash));
            Assert.DoesNotContain("protectedCredentials", (await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.Id == snapshot.Id)).ApplicationCheckpointJson!);
        }
        original = (await service.GetSysUserAsync(target.PublicId))!;
        result = await service.UpdateSysUserAuthenticationAsync(original.Id, Request(original, "Rechazar este nombre"));
        task = await TaskAsync(db, result.Value!.GovernedTask!); var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).RejectAsync(task.PublicId, new("No corresponde", flow.PublicId))).Status);
        await using var rejected = fixture.CreateContext();
        Assert.Equal("Nuevo", (await rejected.SysUsers.SingleAsync(x => x.Id == target.Id)).DisplayName);
        Assert.DoesNotContain("protectedCredentials", (await rejected.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).ApplicationCheckpointJson!);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task UserApplicationRollsBackProfileMembershipsAuditAndCheckpointWhileRealHeartbeatCanContinue()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver, _, _) = await SeedAsync(db);
        var target = new SysUser { Username = "rollback", Email = "rollback@example.invalid", DisplayName = "Conservar", IsActive = true };
        var role = new SysRole { Code = "ROL_ATOMICO", Name = "Rol atómico", IsActive = true }; db.AddRange(target, role); await db.SaveChangesAsync();
        var original = (await Users(db, requester).GetSysUserAsync(target.PublicId))!;
        var request = new PutSysUserRequest { Username = original.Username, Email = original.Email, DisplayName = "Revertir", IsActive = false, PersonId = null,
            RowVersion = original.RowVersion, SysGroupIds = [], SysRoleIds = [role.PublicId],
            SysGroupCollectionVersion = original.SysGroupCollectionVersion, SysRoleCollectionVersion = original.SysRoleCollectionVersion,
            OperationReason = "Revisar perfil y membresías." };
        var result = await Users(db, requester).UpdateSysUserAsync(original.Id, request); Assert.True(result.Status == OperationStatus.Success, result.Error);
        var task = await TaskAsync(db, result.Value!.GovernedTask!); await ApproveAllAsync(db, approver, task);
        task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync(); var auditCount = await db.AuditLogs.CountAsync();
        var published = false;
        var audit = new CallbackAudit(async (action, entity) =>
        {
            if (action != "Update" || entity != nameof(SysUser)) return;
            await using var connection = new SqlConnection(db.Database.GetConnectionString()); await connection.OpenAsync();
            await using var command = connection.CreateCommand(); command.CommandTimeout = 4;
            command.CommandText = "UPDATE [sataxis].[ExecutionQueueItem] SET [LastHeartbeatAt]=SYSUTCDATETIME(),[ProgressPercent]=37 WHERE [Id]=@id";
            command.Parameters.AddWithValue("@id", task.Id); Assert.Equal(1, await command.ExecuteNonQueryAsync()); published = true;
            throw new InvalidOperationException("Fallo de auditoría simulado después de escribir el modelo.");
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => Users(db, requester, audit).ApplyModelByInternalTaskIdAsync(task.Id)); Assert.True(published);
        await using (var verify = fixture.CreateContext())
        {
            var saved = await verify.SysUsers.SingleAsync(x => x.Id == target.Id); Assert.True(saved.IsActive); Assert.Equal("Conservar", saved.DisplayName);
            Assert.Empty(await verify.SysUserRoles.Where(x => x.SysUserId == target.Id).ToArrayAsync()); Assert.Equal(auditCount, await verify.AuditLogs.CountAsync());
            Assert.Null((await verify.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id)).AppliedAt);
            var queue = await verify.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id); Assert.Equal(37, queue.ProgressPercent); Assert.NotNull(queue.LastHeartbeatAt);
        }
        await Users(db, requester).ApplyModelByInternalTaskIdAsync(task.Id);
        await using var retried = fixture.CreateContext(); Assert.False((await retried.SysUsers.SingleAsync(x => x.Id == target.Id)).IsActive);
        Assert.True(await retried.SysUserRoles.AnyAsync(x => x.SysUserId == target.Id && x.SysRoleId == role.Id));
    }

    private sealed class SecretProtector : IConfigurationSecretProtector
    {
        private readonly Dictionary<string, string> _values = [];
        public bool IsProtected(string? value) => value?.StartsWith("protegido:", StringComparison.Ordinal) == true;
        public string Protect(string? value) { var token = "protegido:" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32)); _values.Add(token, value ?? ""); return token; }
        public string Unprotect(string? value) => _values[value ?? ""];
    }
    private sealed class CallbackAudit(Func<string, string, Task> callback) : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId, object? oldValues = null, object? newValues = null,
            string result = "Success", string justification = "", CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null, string? source = null,
            Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => callback(action, targetEntityType);
    }
}
