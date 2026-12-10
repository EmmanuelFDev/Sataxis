using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class AdministrativeRecoverySqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RecoversOnlyBootstrapAccountAndRollsBackIfAuditFails()
    {
        const string oldPassword = "Contraseña anterior de prueba";
        const string newPassword = "Contraseña nueva de prueba";
        const string reason = "Recuperación administrativa en SQL aislado.";
        const string windowsOperator = @"DOMINIO\operador";
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var hasher = new Pbkdf2PasswordHasher();
        var user = new SysUser { Username = "inicial", Email = "inicial@example.invalid", IsActive = false, IsDeleted = true,
            PasswordHash = hasher.HashPassword(oldPassword), FailedLoginAttempts = 5, LockedUntil = DateTimeOffset.UtcNow.AddMinutes(15) };
        var other = new SysUser { Username = "otro", Email = "otro@example.invalid", PasswordHash = hasher.HashPassword(newPassword) };
        var role = new SysRole { Code = SysRoleCodes.SuperAdministrator, Name = "Administrador", IsSystemRole = true, IsActive = false, IsDeleted = true };
        await using (var setup = fixture.CreateContext())
        {
            setup.AddRange(user, other, role, new SystemParameter { Key = "AllowInternalUsers", Value = "false" });
            await setup.SaveChangesAsync();
            setup.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id, IsSystemAssignment = true, IsDeleted = true });
            setup.Add(new SysRoleResourcePermission { SysRoleId = role.Id, PermissionKey = ConfigurationPermissions.Read });
            await setup.SaveChangesAsync();
        }

        await using (var failed = fixture.CreateContext())
        {
            var recovery = new AdministrativeRecoveryService(failed, hasher, new FailingAudit());
            await Assert.ThrowsAsync<InvalidOperationException>(() => recovery.RestoreAsync(windowsOperator, newPassword, reason));
        }
        await using (var check = fixture.CreateContext())
        {
            Assert.False((await check.SysUsers.IgnoreQueryFilters().SingleAsync(x => x.Id == user.Id)).IsActive);
            Assert.Empty(await check.AuditLogs.ToArrayAsync());
            Assert.Single(await check.SysRoleResourcePermissions.IgnoreQueryFilters().ToArrayAsync());
            Assert.Single(await check.SystemParameters.ToArrayAsync());
        }

        var actor = PartialUpdateSqlFixture.CurrentUser();
        await using var db = fixture.CreateContext();
        var audit = new AuditWriter(db, actor, NullLogger<AuditWriter>.Instance);
        await new AdministrativeRecoveryService(db, hasher, audit).RestoreAsync(windowsOperator, newPassword, reason);
        var evidence = await db.AuditLogs.SingleAsync(entry => entry.Action == "RecoverAdministrator");
        Assert.Equal(windowsOperator, evidence.Username);
        Assert.Equal(user.PublicId, evidence.TargetEntityPublicId);
        Assert.Equal(reason, evidence.Justification);
        Assert.Equal("SATAxis.DbInstaller", evidence.Source);
        Assert.DoesNotContain(newPassword, evidence.OldValuesJson + evidence.NewValuesJson);
        Assert.DoesNotContain("PasswordHash", evidence.OldValuesJson + evidence.NewValuesJson);
        Assert.Equal("false", await db.SystemParameters.Where(x => x.Key == "AllowInternalUsers").Select(x => x.Value).SingleAsync());
        var grants = await db.SysRoleResourcePermissions.Select(x => x.PermissionKey).OrderBy(x => x).ToArrayAsync();
        Assert.Equal(SecurityAdministrationPermissions.RecoveryGrants.Append(ConfigurationPermissions.Read).Order(), grants.Order());

        var tokens = new JwtTokenFactory(Options.Create(new JwtOptions
        {
            Secret = new string('t', 64), Issuer = "prueba", Audience = "prueba"
        }));
        var auth = new AuthService(db, hasher, tokens, actor, audit, null!, new ConfigurationBuilder().Build());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => auth.LoginAsync(new LoginRequest(user.Username, oldPassword)));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => auth.LoginAsync(new LoginRequest(other.Username, newPassword)));
        var login = await auth.LoginAsync(new LoginRequest(user.Username, newPassword));
        Assert.Equal(user.PublicId, login.SysUser.SysUserPublicId);
        var recoveredGrants = Assert.IsAssignableFrom<IReadOnlyList<string>>(login.SysUser.ResourcePermissionKeys);
        Assert.All(SecurityAdministrationPermissions.RecoveryGrants, key => Assert.Contains(key, recoveredGrants));
        Assert.DoesNotContain("SecurityAdministration.ManagePrivilegedAccess", recoveredGrants);
        var revision = (await new SysUserIdentityResolver(db).ReadActiveSessionAsync(user.PublicId))!.AdministrativeRecoveryRevision;
        Assert.NotNull(revision);
        Assert.Contains(new JwtSecurityTokenHandler().ReadJwtToken(login.AccessToken).Claims,
            claim => claim.Type == JwtTokenFactory.AdministrativeRecoveryRevisionClaim && claim.Value == revision.Value.ToString("D"));
        var state = await db.SystemParameters.SingleAsync(x => x.Key == AdministrativeRecoveryState.Key(user.PublicId));
        state.Value = JsonSerializer.Serialize(new AdministrativeRecoveryState(revision.Value, DateTimeOffset.UtcNow.AddSeconds(-1)));
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => auth.LoginAsync(new LoginRequest(user.Username, newPassword)));
    }

    private sealed class FailingAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
}
