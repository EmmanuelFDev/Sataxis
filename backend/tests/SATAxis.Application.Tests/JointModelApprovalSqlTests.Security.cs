using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class JointModelApprovalSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task LoginAndAdministrativeDeactivationBetweenVotesPreserveAValidSubstitute()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, first, position) = await SeedAsync(db);
        var voter = await AddApproverAsync(db, "titular");
        var alternate = await AddApproverAsync(db, "suplente");
        var group = new SysGroup { Code = "SEGUNDO", Name = "Segundo nivel", IsActive = true };
        var hasher = new Pbkdf2PasswordHasher();
        var password = Guid.NewGuid().ToString("N");
        voter.UserType = SysUserTypes.Internal;
        voter.PasswordHash = hasher.HashPassword(password);
        db.Add(group);
        await db.SaveChangesAsync();
        db.SysUserGroups.AddRange(new SysUserGroup { SysGroupId = group.Id, SysUserId = voter.Id },
            new SysUserGroup { SysGroupId = group.Id, SysUserId = alternate.Id });
        await db.SaveChangesAsync();
        await SetAttributeLevelsAsync(db, [new() { UserId = first.PublicId }, new() { GroupId = group.PublicId }]);
        var task = await RequestAttributesAsync(db, requester, position.PublicId);
        await new AccessChangeTaskApplicationService(db, new Actor(first)).ApproveAsync(task.PublicId, new("Primero"));
        var workflow = await db.ApprovalWorkflows.SingleAsync();
        var approval = new ApprovalWorkflowService(db);
        Assert.True(await approval.IsEligibleAsync(workflow, voter.Id, default));
        AuthService Login(SataxisDbContext session) => new(session, hasher,
            new JwtTokenFactory(Options.Create(new JwtOptions { Secret = new string('x', 64), Issuer = "local", Audience = "prueba" })),
            PartialUpdateSqlFixture.CurrentUser(), PartialUpdateSqlFixture.Audit(session), new NoExternalLogin(), new ConfigurationBuilder().Build());

        await using (var login = fixture.CreateContext())
            Assert.Equal(voter.Username, (await Login(login).LoginAsync(new(voter.Username, password))).SysUser.Username);
        Assert.True(await approval.IsEligibleAsync(workflow, voter.Id, default));
        await using var security = fixture.CreateContext();
        Assert.NotNull((await security.SysUsers.AsNoTracking().SingleAsync(x => x.Id == voter.Id)).LastLoginAt);
        var admin = new LocalModelChangeTestActor(requester).ForSubmission();
        var audit = PartialUpdateSqlFixture.Audit(security);
        var users = new SysUserSecurityAssignmentService(new EfApplicationDataSession(security), audit, hasher, admin,
            new AccessChangeTaskApplicationService(security, admin, audit: audit));
        var user = (await users.GetSysUserAsync(voter.PublicId))!;
        var change = await users.UpdateSysUserAsync(user.Id, new PutSysUserRequest
        {
            Username = user.Username, Email = user.Email, DisplayName = user.DisplayName, IsActive = false,
            PersonId = user.PersonId, RowVersion = user.RowVersion, SysGroupIds = user.SysGroupIds, SysRoleIds = user.SysRoleIds,
            SysGroupCollectionVersion = user.SysGroupCollectionVersion, SysRoleCollectionVersion = user.SysRoleCollectionVersion,
            OperationReason = "Baja de seguridad durante aprobación de Posición"
        });
        Assert.True(change.Value?.GovernedTask?.ApplicationStatus == ModelChangeRequestStatuses.Applied, change.Error);
        Assert.Null(change.Value!.GovernedTask!.WorkerJobId);
        Assert.False(await approval.IsEligibleAsync(workflow, voter.Id, default));
        await using (var blocked = fixture.CreateContext())
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Login(blocked).LoginAsync(new(voter.Username, password)));
        Assert.Equal(first.Id, (await security.ApprovalWorkflowDecisions.AsNoTracking().SingleAsync()).SysUserId);
        await using var final = fixture.CreateContext();
        await new AccessChangeTaskApplicationService(final, new Actor(alternate)).ApproveAsync(task.PublicId, new("Suplente"));
        Assert.Equal(new[] { first.Id, alternate.Id }, await final.ApprovalWorkflowDecisions.OrderBy(x => x.Level)
            .Select(x => x.SysUserId).ToArrayAsync());
        Assert.False((await final.SysUsers.AsNoTracking().SingleAsync(x => x.Id == voter.Id)).IsActive);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ExternalGroupRequiresBothTheLoginMembershipAndTheCurrentMapping()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var user = new SysUser { Username = "operador", DisplayName = "Operador", Email = "ad@example.invalid",
            UserType = SysUserTypes.ExternalAd, AuthenticationSource = SysAuthenticationSources.ActiveDirectory, IsActive = true };
        var group = new SysGroup { Code = "AD195", Name = "Operadores", IsActive = true,
            GroupSource = SysGroupSources.ActiveDirectory, ExternalAccountName = "GRUPO195" };
        var role = new SysRole { Code = "OPERADOR", Name = "Operador", IsActive = true };
        db.AddRange(user, group, role);
        await db.SaveChangesAsync();
        db.SysGroupRoles.Add(new SysGroupRole { SysGroupId = group.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync();

        var existing = new NotificationAccessPolicy(db, new DirectorySession(user, ["GRUPO195"]));
        Assert.Equal(role.Id, Assert.Single(await existing.RolesAsync(user.Id, default)).Id);
        await using var admin = fixture.CreateContext();
        var mapping = await admin.SysGroups.SingleAsync(x => x.Id == group.Id);
        mapping.ExternalAccountName = "OTRO195";
        await admin.SaveChangesAsync();
        Assert.Empty(await existing.RolesAsync(user.Id, default));
        var current = new NotificationAccessPolicy(db, new DirectorySession(user, ["OTRO195"]));
        Assert.Equal(role.Id, Assert.Single(await current.RolesAsync(user.Id, default)).Id);
        var withoutGroup = new NotificationAccessPolicy(db, new DirectorySession(user, []));
        Assert.Empty(await withoutGroup.RolesAsync(user.Id, default));
        mapping.IsActive = false;
        await admin.SaveChangesAsync();
        Assert.Empty(await current.RolesAsync(user.Id, default));
    }

    private sealed class DirectorySession(SysUser user, IReadOnlyList<string> membership) : ICurrentSysUserService
    {
        public long? SysUserId => user.Id;
        public Guid? SysUserPublicId => user.PublicId;
        public string Username => user.Username;
        public IReadOnlyList<string> Roles => ["OPERADOR"];
        public IReadOnlyList<string> ExternalGroupAccountNames => membership;
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba de mapeo de Grupos";
        public string CorrelationId => "directorio-195";
        public string RequestPath => "/api";
        public string HttpMethod => "GET";
    }

    private sealed class NoExternalLogin : IExternalDirectoryAuthenticator
    {
        public Task<ExternalDirectoryLoginResult> AuthenticateAsync(string login, string password, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("El ingreso interno no debe consultar un directorio externo.");
    }
}
