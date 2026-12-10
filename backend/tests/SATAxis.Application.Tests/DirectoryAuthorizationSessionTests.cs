using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class DirectoryAuthorizationSessionTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SignInCapturesVerifiedMembershipAndAppliesCurrentMappingsWithoutReadingAdAgain()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var connection = await ExternalDirectoryTechnicalConnectionTests.Connection(db);
        db.SystemParameters.AddRange(
            new SystemParameter { Key = "ActiveDirectoryAuthentication", Value = "true" },
            new SystemParameter { Key = ExternalDirectoryConfiguration.ConnectionKey, Value = connection.PublicId.ToString() });
        var user = new SysUser
        {
            Username = "usuario-ad", DisplayName = "Usuario AD", Email = "usuario-ad@example.invalid",
            AuthenticationSource = SysAuthenticationSources.ActiveDirectory, UserType = SysUserTypes.ExternalAd
        };
        var baseRole = new SysRole { Code = "INGRESO", Name = "Ingreso" };
        var resourceRole = new SysRole { Code = "PUESTOS", Name = "Posiciones" };
        db.AddRange(user, baseRole, resourceRole);
        await db.SaveChangesAsync();
        db.AddRange(new SysUserRole { SysUserId = user.Id, SysRoleId = baseRole.Id },
            new SysRoleResourcePermission { SysRoleId = resourceRole.Id, PermissionKey = PositionPermissions.Read },
            new SysRoleResourcePermission { SysRoleId = resourceRole.Id, PermissionKey = AccessDeviationPermissions.Read },
            new SysRoleResourcePermission { SysRoleId = resourceRole.Id, PermissionKey = AccessDeviationPermissions.ResolveRecipient });
        await db.SaveChangesAsync();

        var directory = new Directory();
        var tokens = new JwtTokenFactory(Options.Create(new JwtOptions
        {
            Secret = new string('a', 64), Issuer = "prueba", Audience = "prueba"
        }));
        var auth = new AuthService(db, new Pbkdf2PasswordHasher(), tokens, PartialUpdateSqlFixture.CurrentUser(),
            new ExternalDirectoryTechnicalConnectionTests.Audit(), directory, new ConfigurationBuilder().Build());
        var initial = await auth.LoginAsync(new(user.Username, "ficticia"));
        var activeSession = ReadActor(initial);
        Assert.NotNull(activeSession.DirectoryAuthorizationSessionId);
        Assert.Empty(activeSession.ExternalGroupAccountNames);
        var firstSession = await db.SysDirectoryAuthorizationSessions.SingleAsync();
        Assert.Equal(activeSession.DirectoryAuthorizationSessionId, firstSession.Id);
        Assert.Contains("grupo-verificado", firstSession.VerifiedGroupsJson, StringComparison.Ordinal);
        Assert.DoesNotContain("grupo-verificado", new JwtSecurityTokenHandler().ReadJwtToken(initial.AccessToken).Payload.SerializeToJson());
        Assert.Empty(await new ResourcePermissionEvaluator(db, activeSession).ReadCurrentAsync(default));

        var group = new SysGroup { Code = "GRUPO_AD", Name = "Grupo AD", GroupSource = SysGroupSources.ActiveDirectory,
            ExternalAccountName = "grupo-verificado", IsActive = true };
        db.SysGroups.Add(group);
        await db.SaveChangesAsync();
        db.SysGroupRoles.Add(new SysGroupRole { SysGroupId = group.Id, SysRoleId = resourceRole.Id });
        await db.SaveChangesAsync();
        await new ResourcePermissionEvaluator(db, activeSession).RequireAsync([PositionPermissions.Read], default);
        Assert.Equal(1, directory.Calls);
        Assert.Contains(resourceRole.Id, (await new NotificationAccessPolicy(db, activeSession).RolesAsync(user.Id, default)).Select(role => role.Id));
        var recipient = new LogicalAccountIncidentAssignment(db);
        Assert.True(await (await recipient.EligibleUsersAsync(default)).AnyAsync(candidate => candidate.Id == user.Id));
        Assert.Equal(user.Id, await recipient.FindEligibleAsync(user.PublicId, default));

        group.IsActive = false;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            new ResourcePermissionEvaluator(db, activeSession).RequireAsync([PositionPermissions.Read], default));
        Assert.False(await (await recipient.EligibleUsersAsync(default)).AnyAsync(candidate => candidate.Id == user.Id));
        group.IsActive = true;
        directory.IsMember = false;
        await db.SaveChangesAsync();
        var next = ReadActor(await auth.LoginAsync(new(user.Username, "ficticia")));
        Assert.Empty(await new ResourcePermissionEvaluator(db, next).ReadCurrentAsync(default));
        Assert.Empty(await ResourcePermissionEvaluator.ReadForRequesterAsync(db, user.Id, default));
        Assert.False(await (await recipient.EligibleUsersAsync(default)).AnyAsync(candidate => candidate.Id == user.Id));
        Assert.Null(await recipient.FindEligibleAsync(user.PublicId, default));
        await new ResourcePermissionEvaluator(db, activeSession).RequireAsync([PositionPermissions.Read], default);

        user.ExternalSecurityIdentifier = "S-1-5-21-2";
        await db.SaveChangesAsync();
        Assert.Empty(await new ResourcePermissionEvaluator(db, activeSession).ReadCurrentAsync(default));
        firstSession.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-1);
        await db.SaveChangesAsync();
        await DirectoryAuthorizationSessions.RemoveExpiredAsync(db, DateTimeOffset.UtcNow, default);
        Assert.False(await db.SysDirectoryAuthorizationSessions.AnyAsync(row => row.Id == firstSession.Id));
        Assert.True(await db.SysDirectoryAuthorizationSessions.AnyAsync(row => row.Id == next.DirectoryAuthorizationSessionId));
    }

    private static CurrentSysUserService ReadActor(LoginResponse response)
    {
        var claims = new JwtSecurityTokenHandler().ReadJwtToken(response.AccessToken).Claims;
        return new CurrentSysUserService(new FixedHttpContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "prueba")) }
        });
    }

    private sealed class FixedHttpContext : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; }
    }

    private sealed class Directory : IExternalDirectoryAuthenticator
    {
        public int Calls { get; private set; }
        public bool IsMember { get; set; } = true;

        public Task<ExternalDirectoryLoginResult> AuthenticateAsync(string login, string password, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new ExternalDirectoryLoginResult(true, login, "usuario-ad@example.invalid", "Usuario AD",
                "PRUEBAS", "CN=Usuario,DC=prueba", "objeto-ficticio", "S-1-5-21-1", IsMember
                    ? [new ExternalDirectoryGroupDto("Grupo", "CN=Grupo,DC=prueba", "S-1-5-21-3", "grupo-verificado")]
                    : []));
        }
    }
}
