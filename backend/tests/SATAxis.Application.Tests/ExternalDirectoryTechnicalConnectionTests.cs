using System.IdentityModel.Tokens.Jwt;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using SATAxis.Application.Notifications;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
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

public sealed class ExternalDirectoryTechnicalConnectionTests
{
    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(30, true)]
    [InlineData(60, true)]
    [InlineData(61, false)]
    public void TechnicalConnectionOwnsTheBoundedLdapTimeout(int seconds, bool valid)
    {
        var configuration = JsonSerializer.SerializeToElement(new { timeoutSeconds = seconds });
        Assert.Equal(valid, !TechnicalConnectionUpdateConfiguration.Validate(TechnicalConnectionTypes.ActiveDirectoryLdap, configuration).Any());
    }

    [Fact]
    public async Task AuthenticationUsesCanonicalAccountAndUnionsCurrentAdLocalAndDirectRoles()
    {
        await using var db = Database();
        var user = new SysUser { Username = "ana", Email = "anterior@prueba.invalid", DisplayName = "Nombre administrado", UserType = SysUserTypes.ExternalAd,
            AuthenticationSource = SysAuthenticationSources.ActiveDirectory, ExternalObjectId = "objeto-anterior", ExternalSecurityIdentifier = "sid-anterior" };
        var local = new SysGroup { Code = "LOCAL", Name = "Reportes", GroupSource = SysGroupSources.Internal };
        var ad = new SysGroup { Code = "ETIQUETA_LOCAL", Name = "Auditores", GroupSource = SysGroupSources.ActiveDirectory, ExternalAccountName = "SATAXIS_AUDITORES" };
        var forged = new SysGroup { Code = "FORGED", Name = "Administración", GroupSource = SysGroupSources.ActiveDirectory, ExternalAccountName = "NO_PERTENECE" };
        var directRole = new SysRole { Code = "DIRECTO", Name = "Directo" };
        var localRole = new SysRole { Code = "REPORTES", Name = "Reportes" };
        var adRole = new SysRole { Code = "AUDITORIA", Name = "Auditoría" };
        var forbiddenRole = new SysRole { Code = "PROHIBIDO", Name = "No corresponde" };
        db.AddRange(user, local, ad, forged, directRole, localRole, adRole, forbiddenRole);
        await db.SaveChangesAsync();
        db.AddRange(new SysUserGroup { SysUserId = user.Id, SysGroupId = local.Id, Source = SysGroupSources.Internal },
            new SysUserGroup { SysUserId = user.Id, SysGroupId = forged.Id, Source = SysGroupSources.Internal },
            new SysUserRole { SysUserId = user.Id, SysRoleId = directRole.Id },
            new SysGroupRole { SysGroupId = local.Id, SysRoleId = localRole.Id },
            new SysGroupRole { SysGroupId = ad.Id, SysRoleId = adRole.Id },
            new SysGroupRole { SysGroupId = ad.Id, SysRoleId = localRole.Id },
            new SysGroupRole { SysGroupId = forged.Id, SysRoleId = forbiddenRole.Id });
        db.SystemParameters.AddRange(new SystemParameter { Key = "ActiveDirectoryAuthentication", Value = "true" },
            new SystemParameter { Key = ExternalDirectoryConfiguration.ConnectionKey, Value = Guid.NewGuid().ToString() });
        await db.SaveChangesAsync();
        var directory = new Directory("ana", "nuevo@prueba.invalid", [new("Nombre visible distinto", "CN=Otro,OU=Nueva,DC=prueba,DC=invalid", "sid-grupo-nuevo", "sataxis_auditores")]);
        var auth = Auth(db, directory);
        var result = await auth.LoginAsync(new("nuevo@prueba.invalid", "contraseña-ficticia"));
        Assert.Equal(user.PublicId, result.SysUser.SysUserPublicId);
        Assert.Equal(new[] { "AUDITORIA", "DIRECTO", "REPORTES" }, result.SysUser.Roles.Order());
        Assert.Equal(new[] { "Auditores", "Reportes" }, result.SysUser.Groups!.Order());
        Assert.Equal("objeto-nuevo", user.ExternalObjectId);
        Assert.Equal("sid-nuevo", user.ExternalSecurityIdentifier);
        Assert.Equal("anterior@prueba.invalid", result.SysUser.Email);
        Assert.Equal("Nombre administrado", result.SysUser.DisplayName);
        Assert.Equal(1, await db.SysUsers.CountAsync());
        directory.Groups = [];
        var next = await auth.LoginAsync(new("ana@prueba.invalid", "contraseña-ficticia"));
        Assert.Equal(new[] { "DIRECTO", "REPORTES" }, next.SysUser.Roles.Order());
        Assert.DoesNotContain("PROHIBIDO", next.SysUser.Roles);
    }

    [Fact]
    public async Task ChangeTaskReadAndDispatchUseVerifiedAdMembershipAndCurrentLocalPermissions()
    {
        await using var db = Database();
        var user = new SysUser
        {
            Username = "ana", Email = "ana@prueba.invalid", UserType = SysUserTypes.ExternalAd,
            AuthenticationSource = SysAuthenticationSources.ActiveDirectory
        };
        var group = new SysGroup
        {
            Code = "GRUPO_LOCAL", Name = "Nombre visible", GroupSource = SysGroupSources.ActiveDirectory,
            ExternalAccountName = "GRUPO_AD"
        };
        var role = new SysRole
        {
            Code = "OPERADOR_DE_PRUEBA", Name = "Operador de prueba"
        };
        db.AddRange(user, group, role,
            new SystemParameter { Key = "ActiveDirectoryAuthentication", Value = "true" },
            new SystemParameter { Key = ExternalDirectoryConfiguration.ConnectionKey, Value = Guid.NewGuid().ToString() });
        await db.SaveChangesAsync();
        var assignment = new SysGroupRole { SysGroupId = group.Id, SysRoleId = role.Id };
        db.Add(assignment);
        await ChangeTaskTestActor.SetPermissionsAsync(db, role.Id, view: true, dispatch: true, retryDispatch: false);

        var directory = new Directory(user.Username, user.Email, [new("Otra etiqueta", "", "", "grupo_ad")]);
        var login = await Auth(db, directory).LoginAsync(new(user.Username, "contraseña-ficticia"));
        Assert.Equal(new[] { role.Code }, login.SysUser.Roles);
        Assert.Empty(await db.SysUserRoles.ToListAsync());
        var principal = new JwtSecurityTokenHandler().ValidateToken(login.AccessToken, new TokenValidationParameters
        {
            ValidIssuer = "prueba", ValidAudience = "prueba",
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(new string('k', 64)))
        }, out _);
        var http = new DefaultHttpContext { User = principal };
        var current = new CurrentSysUserService(new HttpContextAccessor { HttpContext = http });
        using var provider = new ServiceCollection()
            .AddSingleton<IUserNotificationCenterService>(new UserNotificationCenterService(db, current))
            .AddSingleton<IChangeTaskAuthorization>(new ChangeTaskAuthorization(db, current))
            .BuildServiceProvider();
        http.RequestServices = provider;

        async Task<IActionResult?> AuthorizeAsync()
        {
            var context = new AuthorizationFilterContext(new ActionContext(http, new RouteData(), new()), []);
            await new AccessTaskReadPermissionAttribute().OnAuthorizationAsync(context);
            return context.Result;
        }

        Assert.Null(await AuthorizeAsync());
        var operations = provider.GetRequiredService<IChangeTaskAuthorization>();
        Assert.True(await operations.CanOperateAsync(ChangeTaskAction.Dispatch, default));
        Assert.False(await operations.CanOperateAsync(ChangeTaskAction.Withdraw, default));
        Assert.True((await GovernedOperationPermissions.LoadAsync(db, current, default)).CanReadChangeTasks);

        group.ExternalAccountName = "OTRA_CUENTA";
        await db.SaveChangesAsync();
        Assert.IsType<ForbidResult>(await AuthorizeAsync());

        group.ExternalAccountName = "GRUPO_AD";
        await ChangeTaskTestActor.SetPermissionsAsync(db, role.Id, view: true, dispatch: false, retryDispatch: false);
        Assert.Null(await AuthorizeAsync());
        Assert.False(await operations.CanOperateAsync(ChangeTaskAction.Dispatch, default));

        role.IsActive = false;
        await db.SaveChangesAsync();
        Assert.IsType<ForbidResult>(await AuthorizeAsync());

        role.IsActive = true;
        assignment.IsDeleted = true;
        await db.SaveChangesAsync();
        Assert.IsType<ForbidResult>(await AuthorizeAsync());

        assignment.IsDeleted = false;
        group.IsActive = false;
        await db.SaveChangesAsync();
        Assert.IsType<ForbidResult>(await AuthorizeAsync());

        // Una membresía local antigua no acredita pertenencia a Active Directory.
        group.IsActive = true;
        db.Add(new SysUserGroup { SysUserId = user.Id, SysGroupId = group.Id, Source = SysGroupSources.Internal });
        await db.SaveChangesAsync();
        foreach (var claim in principal.FindAll(JwtTokenFactory.ExternalGroupAccountNameClaim).ToList())
            ((System.Security.Claims.ClaimsIdentity)principal.Identity!).RemoveClaim(claim);
        Assert.Null(await AuthorizeAsync());
        var sessionClaim = Assert.Single(principal.FindAll(JwtTokenFactory.DirectoryAuthorizationSessionClaim));
        ((System.Security.Claims.ClaimsIdentity)principal.Identity!).RemoveClaim(sessionClaim);
        Assert.IsType<ForbidResult>(await AuthorizeAsync());

        db.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
        await db.SaveChangesAsync();
        Assert.Null(await AuthorizeAsync());
    }

    [Fact]
    public async Task CanonicalAssociationRejectsInternalAndDeletedUsersAndDirectoryFailure()
    {
        await using var db = Database();
        var user = new SysUser { Username = "ana", Email = "otra@prueba.invalid", UserType = SysUserTypes.Internal };
        db.Add(user);
        db.SystemParameters.Add(new SystemParameter { Key = "ActiveDirectoryAuthentication", Value = "true" });
        await db.SaveChangesAsync();
        var directory = new Directory("ana", "ad@prueba.invalid", []);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Auth(db, directory).LoginAsync(new("ad@prueba.invalid", "ficticia")));
        Assert.Equal(SysUserTypes.Internal, user.UserType);
        user.UserType = SysUserTypes.ExternalAd; user.AuthenticationSource = SysAuthenticationSources.ActiveDirectory; user.IsDeleted = true;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Auth(db, directory).LoginAsync(new("ad@prueba.invalid", "ficticia")));
        user.IsDeleted = false; user.ExternalSecurityIdentifier = "sin-modificar"; await db.SaveChangesAsync();
        directory.Succeeded = false;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Auth(db, directory).LoginAsync(new("ad@prueba.invalid", "ficticia")));
        Assert.Equal("sin-modificar", user.ExternalSecurityIdentifier);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ManualAssignmentsRejectAdGroupsAndExposeOnlyInternalCandidates()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(SysUser));
        var user = new SysUser { RowVersion = new byte[8], Username = "ana", Email = "ana@example.invalid", DisplayName = "Ana", UserType = SysUserTypes.ExternalAd };
        var local = new SysGroup { Code = "LOCAL", Name = "Local" };
        var ad = new SysGroup { Code = "AD", Name = "AD", GroupSource = SysGroupSources.ActiveDirectory, ExternalAccountName = "AD" };
        db.AddRange(user, local, ad); await db.SaveChangesAsync();
        var audit = new Audit();
        var service = new SysUserSecurityAssignmentService(new EfApplicationDataSession(db), audit, new Pbkdf2PasswordHasher());
        SysUserSecurityAssignmentService Writer() => new(new EfApplicationDataSession(db), audit, new Pbkdf2PasswordHasher(), actor,
            new AccessChangeTaskApplicationService(db, actor.ForSubmission(), audit: audit));
        var baseline = (await service.GetSysGroupsAsync(user.PublicId)).Value!;
        Assert.Equal(local.PublicId, Assert.Single(baseline.Items).Id);
        var denied = await Writer().SyncSysGroupsAsync(user.PublicId, [ad.PublicId], baseline.CollectionVersion);
        Assert.Equal(OperationStatus.ValidationError, denied.Status);
        Assert.Empty(await db.SysUserGroups.ToListAsync());
        var assigned = await Writer().SyncSysGroupsAsync(user.PublicId, [local.PublicId], baseline.CollectionVersion);
        Assert.Equal(OperationStatus.Success, assigned.Status);
        Assert.True(Assert.Single(assigned.Value!.Items).Assigned);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task GroupMappingRequiresOneUniqueAccountNameAndIgnoresLocalLabels()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = await LocalModelChangeTestActor.CreateAsync(db);
        db.ActionGovernancePolicies.Add(new ActionGovernancePolicy { Code = "DIRECT_GROUP_CREATE", Name = "Alta directa del fixture",
            EntityType = nameof(SysGroup), OperationType = ExecutionOperationTypes.Create, ExecutionMode = ActionExecutionModes.Immediate,
            RequiredApprovalCount = 0, Status = GovernancePolicyStatuses.Active });
        await db.SaveChangesAsync();
        var audit = new Audit();
        SysSecurityCatalogService Writer() => new(new EfApplicationDataSession(db), audit,
            new AccessChangeTaskApplicationService(db, actor.ForSubmission(), audit: audit));
        var valid = new SaveSysGroupRequest("LOCAL", "Etiqueta", "", SysGroupSources.ActiveDirectory, "sataxis_auditores", true);
        Assert.Equal(OperationStatus.ValidationError, (await Writer().CreateGroupAsync(valid with { ExternalAccountName = "" })).Status);
        Assert.Equal(OperationStatus.ValidationError, (await Writer().CreateGroupAsync(valid with { ExternalAccountName = "CN=Grupo,DC=prueba" })).Status);
        Assert.Equal(OperationStatus.Success, (await Writer().CreateGroupAsync(valid)).Status);
        Assert.Equal(OperationStatus.ValidationError, (await Writer().CreateGroupAsync(valid with { Code = "OTRO", ExternalAccountName = "SATAXIS_AUDITORES" })).Status);
        var group = await db.SysGroups.SingleAsync();
        Assert.False(AuthService.MatchesExternalGroup(group, AuthService.BuildExternalGroupKeySet([new("Etiqueta", "", "", "OTRO")])));
        Assert.True(AuthService.MatchesExternalGroup(group, AuthService.BuildExternalGroupKeySet([new("No coincide", "", "", "SATAXIS_AUDITORES")])));
    }

    [Fact]
    public async Task GlobalConfigurationIsEmptyAndRetiredFieldsCannotBeEdited()
    {
        await using var db = Database();
        var service = Configuration(db, new Probe());
        var baseline = await service.GetSnapshotAsync();
        Assert.False(baseline.ExternalDirectory.Enabled);
        Assert.Null(baseline.ExternalDirectory.TechnicalConnectionId);
        foreach (var key in new[] { "ExternalDirectoryServer", "ExternalDirectoryBindPassword", "ExternalDirectoryUserFilter", "ExternalDirectoryGroupAttribute" })
        {
            Assert.DoesNotContain(key, baseline.Settings.Keys);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateAsync(new() { RowVersion = baseline.RowVersion, Values = new Dictionary<string, string?>() { [key] = "valor" } }));
            db.ChangeTracker.Clear();
        }
    }

    [Fact]
    public async Task TechnicalProbeAndConfigurationReadProtectedConnectionWithoutCreatingSessionsOrUsers()
    {
        await using var db = Database();
        var connection = await Connection(db);
        var probe = new Probe();
        var service = Configuration(db, probe);
        var baseline = await service.GetSnapshotAsync();
        await service.UpdateAsync(new() { RowVersion = baseline.RowVersion, Values = new Dictionary<string, string?>()
        { [ExternalDirectoryConfiguration.ConnectionKey] = connection.PublicId.ToString(), ["ExternalDirectorySearchBaseDn"] = "DC=prueba,DC=invalid", ["ActiveDirectoryAuthentication"] = "true" } });
        Assert.Equal(1, probe.Calls);
        Assert.Equal("secreto-ficticio", probe.Password);
        Assert.Equal(30, probe.TimeoutSeconds);
        var snapshot = await service.GetSnapshotAsync();
        Assert.True(snapshot.ExternalDirectory.Configured);
        Assert.Equal(connection.PublicId, snapshot.ExternalDirectory.TechnicalConnectionId);
        Assert.DoesNotContain("secreto-ficticio", JsonSerializer.Serialize(snapshot));
        Assert.Empty(await db.SysUsers.ToListAsync());
        Assert.Empty(await db.SysUserGroups.ToListAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
    }

    [Fact]
    public async Task InitialSchemaContainsOnlyUsefulGroupAndUserFields()
    {
        await using var db = Database();
        var group = db.Model.FindEntityType(typeof(SysGroup))!;
        foreach (var name in new[] { "ExternalProvider", "ExternalDomain", "ExternalKey", "ExternalDistinguishedName", "ExternalSecurityIdentifier" })
            Assert.Null(group.FindProperty(name));
        Assert.NotNull(group.FindProperty(nameof(SysGroup.ExternalAccountName)));
        Assert.Null(db.Model.FindEntityType(typeof(SysUser))!.FindProperty("DirectoryDomain"));
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SaveSysGroupRequest>("""{"code":"G","name":"Grupo","description":"","groupSource":"Internal","externalAccountName":"","externalDomain":"retirado","isActive":true}""", json));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SaveSysUserRequest>("""{"username":"ana","email":"","displayName":"Ana","userType":"ExternalAd","directoryDomain":"retirado","isActive":true,"personId":null}""", json));
    }

    // Estas pruebas cubren cálculo/validación; atomicidad y bloqueos se comprueban en la clase SQL real.
    private static SataxisDbContext Database() => new(new DbContextOptionsBuilder<SataxisDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
        .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
    internal static EnterpriseConfigurationService Configuration(SataxisDbContext db, IExternalDirectoryConnectionProbe probe)
        => new(db, new ExecutionQueueService(db), DispatchProxy.Create<IDemoDataService, Demo>(), null!, new Audit(), new Protector(), directoryProbe: probe);
    internal static async Task<TechnicalConnection> Connection(SataxisDbContext db)
    {
        var platform = new TechnicalPlatform { Code = "AD-" + Guid.NewGuid().ToString("N"), Name = "AD" };
        db.Add(platform); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "CONEXION-" + Guid.NewGuid().ToString("N"), Name = "Conexión de prueba", Type = TechnicalConnectionTypes.ActiveDirectoryLdap,
            TechnicalPlatformId = platform.Id, Status = "Active", ConfigurationJson = JsonSerializer.Serialize(new { ldapServer = "dc.prueba.invalid", port = 389,
                ldapAuthentication = "Negotiate", domainNetbios = "PRUEBA", domainDns = "prueba.invalid", username = "servicio" }) };
        db.Add(connection); await db.SaveChangesAsync();
        db.Add(new TechnicalConnectionParameter { TechnicalConnectionId = connection.Id, Key = "password", Value = "protegido:secreto-ficticio", IsSensitive = true });
        await db.SaveChangesAsync(); return connection;
    }
    private static AuthService Auth(SataxisDbContext db, Directory directory) => new(db, new Pbkdf2PasswordHasher(),
        new JwtTokenFactory(Options.Create(new JwtOptions { Secret = new string('k', 64), Issuer = "prueba", Audience = "prueba" })),
        PartialUpdateSqlFixture.CurrentUser(), new Audit(), directory, new ConfigurationBuilder().Build());
    internal sealed class Probe : IExternalDirectoryConnectionProbe
    {
        public int Calls { get; private set; }
        public bool Fail { get; set; }
        public string Password { get; private set; } = "";
        public int TimeoutSeconds { get; private set; }
        public Task VerifyAsync(ActiveDirectoryOptions options, CancellationToken cancellationToken)
        { Calls++; Password = options.BindPassword; TimeoutSeconds = options.TimeoutSeconds; return Fail ? Task.FromException(new ValidationException("Fallo técnico simulado.")) : Task.CompletedTask; }
    }
    internal sealed class Protector : IConfigurationSecretProtector
    {
        public bool IsProtected(string? value) => value?.StartsWith("protegido:") == true;
        public string Protect(string? value) => "protegido:" + value;
        public string Unprotect(string? value) => IsProtected(value) ? value![10..] : value ?? "";
    }
    private class Demo : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name == nameof(IDemoDataService.GetStatusAsync)
            ? Task.FromResult(new DemoDataStatusDto(false, false, "NotLoaded", 0, null, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0))
            : throw new InvalidOperationException("Operación del escenario fuera de esta prueba.");
    }
    private sealed class Directory(string username, string email, IReadOnlyList<ExternalDirectoryGroupDto> groups) : IExternalDirectoryAuthenticator
    {
        public IReadOnlyList<ExternalDirectoryGroupDto> Groups { get; set; } = groups;
        public bool Succeeded { get; set; } = true;
        public Task<ExternalDirectoryLoginResult> AuthenticateAsync(string login, string password, CancellationToken cancellationToken = default)
            => Task.FromResult(new ExternalDirectoryLoginResult(Succeeded, username, email, "Ana", "PRUEBA", "CN=Ana,DC=prueba,DC=invalid", "objeto-nuevo", "sid-nuevo", Groups, "Fallo simulado."));
    }
    internal sealed class Audit : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null) => Task.CompletedTask;
    }
}
