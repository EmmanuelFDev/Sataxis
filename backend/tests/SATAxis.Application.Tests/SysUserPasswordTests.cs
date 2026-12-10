using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SATAxis.Api.Controllers;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed class SysUserPasswordTests(ITestOutputHelper output)
{
    private const string Prefix = "SATAxisUserPasswordTest_";
    private const string InitialPassword = " Clave-ficticia-inicial-123! ";
    private const string NewPassword = " Clave-ficticia-nueva-456! ";

    private static async Task<PutSysUserAuthenticationRequest> AuthenticationRequest(ISysUserSecurityAssignmentService service, Guid id, SaveSysUserRequest input)
    {
        var current = await service.GetSysUserAsync(id);
        return new() { RowVersion = current?.RowVersion ?? new byte[8], Username = input.Username ?? string.Empty,
            Email = input.Email ?? string.Empty, DisplayName = input.DisplayName ?? string.Empty, IsActive = input.IsActive, PersonId = input.PersonId,
            UserType = input.UserType, Password = input.Password, PasswordConfirmation = input.PasswordConfirmation,
            SysGroupIds = current?.SysGroupIds ?? [], SysRoleIds = current?.SysRoleIds ?? [],
            SysGroupCollectionVersion = current?.SysGroupCollectionVersion ?? new byte[32], SysRoleCollectionVersion = current?.SysRoleCollectionVersion ?? new byte[32] };
    }

    [Fact]
    public void SaveRequestTextAndPublicResponsesDoNotExposeCredentials()
    {
        var request = Input("prueba", InitialPassword);
        Assert.DoesNotContain(InitialPassword, request.ToString());
        Assert.DoesNotContain(nameof(SaveSysUserRequest.PasswordConfirmation), request.ToString());
        var responseProperties = typeof(SysUserResponse).GetProperties().Select(x => x.Name);
        Assert.DoesNotContain(responseProperties, name => name.Contains("Password", StringComparison.OrdinalIgnoreCase));
        var entityJson = JsonSerializer.Serialize(new SysUser { PasswordHash = "hash-ficticio", PasswordMetadata = "metadato-ficticio" });
        Assert.DoesNotContain("hash-ficticio", entityJson);
        Assert.DoesNotContain("metadato-ficticio", entityJson);
    }

    [Theory]
    [InlineData(nameof(SysUsersController.Create), SysRoleCodes.SuperAdministrator, true)]
    [InlineData(nameof(SysUsersController.Update), SysRoleCodes.SuperAdministrator, true)]
    [InlineData(nameof(SysUsersController.Create), SysRoleCodes.IamAdministrator, false)]
    [InlineData(nameof(SysUsersController.Update), SysRoleCodes.IamAdministrator, false)]
    [InlineData(nameof(SysUsersController.Create), "", false)]
    [InlineData(nameof(SysUsersController.Update), "", false)]
    [InlineData(nameof(SysUsersController.Patch), SysRoleCodes.SuperAdministrator, true)]
    [InlineData(nameof(SysUsersController.Patch), SysRoleCodes.IamAdministrator, false)]
    [InlineData(nameof(SysUsersController.Patch), "", false)]
    [InlineData(nameof(SysUsersController.UpdateAuthentication), SysRoleCodes.SuperAdministrator, true)]
    [InlineData(nameof(SysUsersController.UpdateAuthentication), SysRoleCodes.IamAdministrator, false)]
    [InlineData(nameof(SysUsersController.UpdateAuthentication), "", false)]
    public async Task PasswordWritesRequireTheResourcePermissions(string method, string role, bool allowed)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization();
        services.AddCatalogContractPermissions();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var identity = string.IsNullOrEmpty(role) ? new ClaimsIdentity()
            : new ClaimsIdentity([new Claim(ClaimTypes.Role, role)], "Prueba");
        var context = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = context;
        try
        {
            var controller = typeof(SysUsersController);
            var requirements = controller.GetCustomAttributes<ResourcePermissionAttribute>(true)
                .Concat(controller.GetMethod(method)!.GetCustomAttributes<ResourcePermissionAttribute>(true))
                .SelectMany(attribute => attribute.GetRequirements()).ToArray();
            Assert.NotEmpty(requirements);
            var policy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().AddRequirements(requirements).Build();
            var result = await scope.ServiceProvider.GetRequiredService<IAuthorizationService>()
                .AuthorizeAsync(context.User, context, policy);
            Assert.Equal(allowed, result.Succeeded);
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task PasswordLifecycleAndAuditRollbackWorkOnIsolatedSqlServer()
    {
        var databaseName = Prefix + Guid.NewGuid().ToString("N");
        var connectionString = ConnectionString(databaseName);
        var created = false;
        try
        {
            await ExecuteMasterAsync(databaseName, $"CREATE DATABASE [{databaseName}]");
            created = true;
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(connectionString, sql => sql.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            await using var db = new SataxisDbContext(options);
            var configuration = new ConfigurationBuilder().Build();
            await new DatabaseLifecycleService(db, null!, configuration, NullLogger<DatabaseLifecycleService>.Instance).EnsureSchemaAsync();
            await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(SysUser));
            var hasher = new Pbkdf2PasswordHasher();
            var actor = new TestActor();
            var audit = new AuditWriter(db, actor, NullLogger<AuditWriter>.Instance);
            var service = new SysUserSecurityAssignmentService(new EfApplicationDataSession(db), audit, hasher, actor);

            // Las validaciones deben fallar antes de crear filas, incluso si se llama directamente a la API.
            foreach (var invalid in new[]
                     {
                         Input("sin-clave", null), Input("vacia", ""), Input("espacios", "   "),
                         Input("demasiado-corta", "1234567"),
                         Input("larga", new string('a', 1025)),
                         Input("sin-verificacion", InitialPassword) with { PasswordConfirmation = null },
                         Input("distinta", InitialPassword) with { PasswordConfirmation = NewPassword },
                         Input("externo-clave", InitialPassword) with { UserType = SysUserTypes.ExternalAd },
                         Input("externo-verificacion", null) with { UserType = SysUserTypes.ExternalAd, PasswordConfirmation = InitialPassword },
                         Input("tipo-invalido", InitialPassword) with { UserType = "Desconocido" },
                         Input("correo-largo", InitialPassword) with { Username = "", Email = new string('a', 257), DisplayName = "Nombre" },
                         Input("nombre-largo", InitialPassword) with { Email = new string('a', 257), DisplayName = "" }
                     })
            {
                Assert.Equal(OperationStatus.ValidationError, (await service.CreateSysUserAsync(invalid)).Status);
            }
            Assert.Empty(await db.SysUsers.ToListAsync());
            Assert.Empty(await db.AuditLogs.ToListAsync());

            var input = Input("usuario-interno", InitialPassword);
            Assert.NotNull(input.Username);
            var creation = await service.CreateSysUserAsync(input);
            Assert.Equal(OperationStatus.Success, creation.Status);
            var publicId = creation.Value!.Id;
            Assert.Equal(OperationStatus.ValidationError, (await service.CreateSysUserAsync(
                Input("correo-como-usuario", InitialPassword) with { Username = "", Email = input.Username })).Status);
            db.ChangeTracker.Clear();
            var user = await db.SysUsers.SingleAsync(x => x.PublicId == publicId);
            var originalHash = user.PasswordHash;
            Assert.StartsWith("PBKDF2-SHA256.", originalHash);
            Assert.True(hasher.VerifyPassword(InitialPassword, originalHash));
            Assert.False(hasher.VerifyPassword(InitialPassword.Trim(), originalHash));
            Assert.Equal("PBKDF2-SHA256", user.PasswordMetadata);
            Assert.DoesNotContain(InitialPassword, JsonSerializer.Serialize(creation.Value));

            var role = new SysRole { Code = "TEST_PASSWORD_LOGIN", Name = "Ingreso de prueba", IsActive = true };
            db.SysRoles.Add(role);
            await db.SaveChangesAsync();
            db.SysUserRoles.Add(new SysUserRole { SysUserId = user.Id, SysRoleId = role.Id });
            await db.SaveChangesAsync();
            var auth = new AuthService(db, hasher, new JwtTokenFactory(Options.Create(new JwtOptions
            {
                Secret = new string('k', 64), Issuer = "sataxis-pruebas", Audience = "sataxis-pruebas"
            })), actor, audit, new DisabledDirectory(), configuration);
            Assert.Equal(publicId, (await auth.LoginAsync(new LoginRequest(input.Username, InitialPassword))).SysUser.SysUserPublicId);

            // Una edición normal conserva la credencial y el bloqueo; el reseteo sí los cambia.
            user.FailedLoginAttempts = 5;
            user.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(15);
            await db.SaveChangesAsync();
            var edit = input with { DisplayName = "Nombre editado", Password = null, PasswordConfirmation = null };
            var profile = (await service.GetSysUserAsync(publicId))!;
            Assert.Equal(OperationStatus.Success, (await service.UpdateSysUserAsync(publicId, new PutSysUserRequest {
                SysGroupIds = profile.SysGroupIds, SysRoleIds = profile.SysRoleIds, SysGroupCollectionVersion = profile.SysGroupCollectionVersion, SysRoleCollectionVersion = profile.SysRoleCollectionVersion,
                RowVersion = profile.RowVersion, Username = edit.Username ?? string.Empty,
                Email = edit.Email ?? string.Empty, DisplayName = edit.DisplayName ?? string.Empty, IsActive = edit.IsActive, PersonId = edit.PersonId })).Status);
            db.ChangeTracker.Clear();
            user = await db.SysUsers.SingleAsync(x => x.PublicId == publicId);
            Assert.Equal(originalHash, user.PasswordHash);
            Assert.Equal(5, user.FailedLoginAttempts);
            Assert.NotNull(user.LockedUntil);
            var reset = edit with { Password = NewPassword, PasswordConfirmation = NewPassword };
            Assert.Equal(OperationStatus.Success, (await service.UpdateSysUserAuthenticationAsync(publicId, await AuthenticationRequest(service, publicId, reset))).Status);
            db.ChangeTracker.Clear();
            user = await db.SysUsers.SingleAsync(x => x.PublicId == publicId);
            var resetHash = user.PasswordHash;
            Assert.NotEqual(originalHash, resetHash);
            Assert.True(hasher.VerifyPassword(NewPassword, resetHash));
            Assert.False(hasher.VerifyPassword(InitialPassword, resetHash));
            Assert.Equal(0, user.FailedLoginAttempts);
            Assert.Null(user.LockedUntil);
            Assert.True(user.IsActive);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => auth.LoginAsync(new LoginRequest(input.Username, InitialPassword)));
            Assert.Equal(publicId, (await auth.LoginAsync(new LoginRequest(input.Username, NewPassword))).SysUser.SysUserPublicId);
            Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.Action == "ResetPassword" && x.TargetEntityPublicId == publicId));
            Assert.Equal(OperationStatus.ValidationError, (await service.UpdateSysUserAuthenticationAsync(publicId, await AuthenticationRequest(service, publicId, reset with { PasswordConfirmation = null }))).Status);
            Assert.Equal(OperationStatus.ValidationError, (await service.UpdateSysUserAuthenticationAsync(publicId, await AuthenticationRequest(service, publicId, reset with { PasswordConfirmation = InitialPassword }))).Status);

            // Auditoría y credencial deben confirmar o revertir juntas, tanto en alta como en edición.
            var auditCountBeforeFailure = await db.AuditLogs.CountAsync();
            var failing = new SysUserSecurityAssignmentService(new EfApplicationDataSession(db), new FailingAuditWriter(audit), hasher, actor);
            var failedReset = await AuthenticationRequest(service, publicId, reset with { Password = InitialPassword, PasswordConfirmation = InitialPassword });
            await Assert.ThrowsAsync<InvalidOperationException>(() => failing.UpdateSysUserAuthenticationAsync(publicId, failedReset));
            db.ChangeTracker.Clear();
            await using (var verification = new SataxisDbContext(options))
            {
                Assert.Equal(resetHash, (await verification.SysUsers.SingleAsync(x => x.PublicId == publicId)).PasswordHash);
                Assert.Equal(1, await verification.AuditLogs.CountAsync(x => x.Action == "ResetPassword" && x.TargetEntityPublicId == publicId));
                Assert.Equal(auditCountBeforeFailure, await verification.AuditLogs.CountAsync());
            }
            failing = new SysUserSecurityAssignmentService(new EfApplicationDataSession(db), new FailingAuditWriter(), hasher, actor);
            await Assert.ThrowsAsync<InvalidOperationException>(() => failing.CreateSysUserAsync(Input("alta-revertida", InitialPassword)));
            db.ChangeTracker.Clear();
            Assert.False(await db.SysUsers.AnyAsync(x => x.Username == "alta-revertida"));

            // El usuario externo nunca conserva una credencial local y volver a interno exige una nueva.
            var externalInput = Input("usuario-externo", null) with { UserType = SysUserTypes.ExternalAd, };
            Assert.Equal(OperationStatus.Success, (await service.CreateSysUserAsync(externalInput)).Status);
            var external = edit with { UserType = SysUserTypes.ExternalAd, };
            Assert.Equal(OperationStatus.ValidationError, (await service.UpdateSysUserAuthenticationAsync(publicId, await AuthenticationRequest(service, publicId, external with { Password = NewPassword, PasswordConfirmation = NewPassword }))).Status);
            Assert.Equal(OperationStatus.Success, (await service.UpdateSysUserAuthenticationAsync(publicId, await AuthenticationRequest(service, publicId, external))).Status);
            db.ChangeTracker.Clear();
            user = await db.SysUsers.SingleAsync(x => x.PublicId == publicId);
            Assert.Empty(user.PasswordHash);
            Assert.Equal("AD", user.PasswordMetadata);
            Assert.False(user.AllowLocalPasswordFallback);
            Assert.Equal(SysAuthenticationSources.ActiveDirectory, user.AuthenticationSource);
            Assert.Equal(OperationStatus.ValidationError, (await service.UpdateSysUserAuthenticationAsync(publicId, await AuthenticationRequest(service, publicId, edit))).Status);
            Assert.Equal(OperationStatus.Success, (await service.UpdateSysUserAuthenticationAsync(publicId, await AuthenticationRequest(service, publicId, reset))).Status);

            // Las barreras del ciclo de vida siguen vigentes para el reseteo.
            var pending = new ExecutionQueueItem { EntityType = nameof(SysUser), EntityId = user.Id,
                OperationType = ExecutionOperationTypes.Delete, JobType = "SysUserDeletion", Status = ExecutionQueueStatuses.Paused };
            db.ExecutionQueueItems.Add(pending);
            await db.SaveChangesAsync();
            Assert.Equal(OperationStatus.Conflict, (await service.UpdateSysUserAuthenticationAsync(publicId, await AuthenticationRequest(service, publicId, reset))).Status);
            pending.Status = ExecutionQueueStatuses.Cancelled;
            await db.SaveChangesAsync();
            user = await db.SysUsers.SingleAsync(x => x.PublicId == publicId);
            user.IsDeleted = true;
            await db.SaveChangesAsync();
            Assert.Equal(OperationStatus.NotFound, (await service.UpdateSysUserAuthenticationAsync(publicId, await AuthenticationRequest(service, publicId, reset))).Status);
            Assert.Equal(OperationStatus.NotFound, (await service.UpdateSysUserAuthenticationAsync(Guid.NewGuid(), await AuthenticationRequest(service, publicId, reset))).Status);

            var evidence = JsonSerializer.Serialize(await db.AuditLogs.AsNoTracking().ToListAsync());
            foreach (var secret in new[] { InitialPassword, NewPassword, originalHash, resetHash }) Assert.DoesNotContain(secret, evidence);
            output.WriteLine("Alta, edición, verificación, reseteo, login, rechazo de clave anterior, externos, cambio de tipo, bloqueos y rollback auditado aprobados en SQL Server real.");
        }
        finally
        {
            if (created)
            {
                using var pool = new SqlConnection(connectionString);
                SqlConnection.ClearPool(pool);
                await ExecuteMasterAsync(databaseName, $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
                output.WriteLine("Se eliminó únicamente la base temporal de esta prueba de contraseñas.");
            }
        }
    }

    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task BootstrapLoginSurvivesOneConcurrentUserUpdateOnIsolatedSqlServer()
    {
        var databaseName = Prefix + Guid.NewGuid().ToString("N");
        var connectionString = ConnectionString(databaseName);
        var created = false;
        try
        {
            await ExecuteMasterAsync(databaseName, $"CREATE DATABASE [{databaseName}]");
            created = true;
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(connectionString, sql => sql.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SATAxis:SeedPassword"] = InitialPassword,
                ["SATAxis:SeedAdmin:Username"] = "administrador-inicial",
                ["SATAxis:SeedAdmin:Email"] = "administrador-inicial@example.invalid"
            }).Build();
            var hasher = new Pbkdf2PasswordHasher();
            await using (var setup = new SataxisDbContext(options))
            {
                var lifecycle = new DatabaseLifecycleService(setup, hasher, configuration,
                    NullLogger<DatabaseLifecycleService>.Instance);
                await lifecycle.EnsureSchemaAsync();
            await ExplicitGovernanceTestPolicies.ImmediateAsync(setup, nameof(SysUser));
                await lifecycle.InitializeAsync();
            }

            // El instalador actualiza por SQL al administrador creado por el seed.
            await using (var connection = new SqlConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "UPDATE sataxis.SysUser SET PasswordHash=@Hash, DisplayName=@Name, UpdatedAt=SYSDATETIMEOFFSET() WHERE Username=@Username";
                command.Parameters.AddWithValue("@Hash", hasher.HashPassword(InitialPassword));
                command.Parameters.AddWithValue("@Name", "Administrador inicial de prueba");
                command.Parameters.AddWithValue("@Username", "administrador-inicial");
                Assert.Equal(1, await command.ExecuteNonQueryAsync());
            }

            var actor = new TestActor();
            await using (var db = new SataxisDbContext(options))
            {
                var audit = new AuditWriter(db, actor, NullLogger<AuditWriter>.Instance);
                var auth = new AuthService(db, hasher, TokenFactory(), actor, audit,
                    new DisabledDirectory(), configuration);
                var response = await auth.LoginAsync(new LoginRequest("administrador-inicial", InitialPassword));
                Assert.Contains(SysRoleCodes.SuperAdministrator, response.SysUser.Roles);
            }

            // Otra escritura después de leer SysUser invalida RowVersion una sola vez.
            var concurrentHasher = new OneTimeConcurrentUpdateHasher(hasher, () =>
            {
                using var connection = new SqlConnection(connectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "UPDATE sataxis.SysUser SET DisplayName=DisplayName WHERE Username=@Username";
                command.Parameters.AddWithValue("@Username", "administrador-inicial");
                Assert.Equal(1, command.ExecuteNonQuery());
            });
            await using (var db = new SataxisDbContext(options))
            {
                var audit = new AuditWriter(db, actor, NullLogger<AuditWriter>.Instance);
                var auth = new AuthService(db, concurrentHasher, TokenFactory(), actor, audit,
                    new DisabledDirectory(), configuration);
                var response = await auth.LoginAsync(new LoginRequest("administrador-inicial", InitialPassword));
                Assert.Contains(SysRoleCodes.SuperAdministrator, response.SysUser.Roles);
            }

            // Una contraseña cambiada durante el login obliga a validar de nuevo.
            var changedPasswordHash = hasher.HashPassword(NewPassword);
            var passwordResetHasher = new OneTimeConcurrentUpdateHasher(hasher, () =>
            {
                using var connection = new SqlConnection(connectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "UPDATE sataxis.SysUser SET PasswordHash=@Hash WHERE Username=@Username";
                command.Parameters.AddWithValue("@Hash", changedPasswordHash);
                command.Parameters.AddWithValue("@Username", "administrador-inicial");
                Assert.Equal(1, command.ExecuteNonQuery());
            });
            await using (var db = new SataxisDbContext(options))
            {
                var audit = new AuditWriter(db, actor, NullLogger<AuditWriter>.Instance);
                var auth = new AuthService(db, passwordResetHasher, TokenFactory(), actor, audit,
                    new DisabledDirectory(), configuration);
                await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                    auth.LoginAsync(new LoginRequest("administrador-inicial", InitialPassword)));
            }

            await using (var verification = new SataxisDbContext(options))
            {
                Assert.NotNull((await verification.SysUsers.SingleAsync(x => x.Username == "administrador-inicial")).LastLoginAt);
                Assert.Equal(2, await verification.AuditLogs.CountAsync(x => x.Action == "LoginSucceeded"));
            }
            Assert.Equal(1, concurrentHasher.UpdateCount);
            Assert.Equal(1, passwordResetHasher.UpdateCount);
        }
        finally
        {
            if (created)
            {
                using var pool = new SqlConnection(connectionString);
                SqlConnection.ClearPool(pool);
                await ExecuteMasterAsync(databaseName,
                    $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{databaseName}]");
            }
        }
    }

    private static JwtTokenFactory TokenFactory() => new(Options.Create(new JwtOptions
    {
        Secret = new string('k', 64), Issuer = "sataxis-pruebas", Audience = "sataxis-pruebas"
    }));

    private static SaveSysUserRequest Input(string username, string? password) =>
        new(username, username + "@example.invalid", "Usuario de prueba", SysUserTypes.Internal, true, null, password, password);

    private static string ConnectionString(string database) => new SqlConnectionStringBuilder
    {
        DataSource = "localhost", InitialCatalog = database, IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10
    }.ConnectionString;

    private static async Task ExecuteMasterAsync(string databaseName, string sql)
    {
        if (!databaseName.StartsWith(Prefix, StringComparison.Ordinal) || !Guid.TryParseExact(databaseName[Prefix.Length..], "N", out _))
            throw new InvalidOperationException("La prueba sólo puede operar sobre su base temporal identificada.");
        await using var connection = new SqlConnection(ConnectionString("master"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync();
    }

    private sealed class TestActor : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => null;
        public string Username => "administrador-prueba";
        public IReadOnlyList<string> Roles => new[] { SysRoleCodes.SuperAdministrator };
        public string IpAddress => "127.0.0.1";
        public string UserAgent => "Prueba SQL";
        public string CorrelationId => "prueba-contraseña";
        public string RequestPath => "/api/sysusers";
        public string HttpMethod => "PUT";
    }

    private sealed class DisabledDirectory : IExternalDirectoryAuthenticator
    {
        public bool IsEnabled => false;
        public Task<ExternalDirectoryLoginResult> AuthenticateAsync(string login, string password, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Esta prueba no debe consultar un directorio externo.");
    }

    private sealed class OneTimeConcurrentUpdateHasher(IPasswordHasher inner, Action update) : IPasswordHasher
    {
        private int _updated;
        public int UpdateCount => _updated;
        public string HashPassword(string password) => inner.HashPassword(password);
        public bool VerifyPassword(string password, string storedHash)
        {
            var valid = inner.VerifyPassword(password, storedHash);
            if (valid && Interlocked.Exchange(ref _updated, 1) == 0) update();
            return valid;
        }
    }

    private sealed class FailingAuditWriter(IAuditWriter? priorAudit = null) : IAuditWriter
    {
        public Task WriteAsync(string action, string targetEntityType, Guid? targetEntityPublicId,
            object? oldValues = null, object? newValues = null, string result = "Success", string justification = "",
            CancellationToken cancellationToken = default, string? module = null, string? category = null,
            string? severity = null, string? eventType = null, string? message = null, string? errorCode = null,
            string? source = null, Guid? sysUserPublicIdOverride = null, string? usernameOverride = null)
            => priorAudit is not null && action != "ResetPassword"
                ? priorAudit.WriteAsync(action, targetEntityType, targetEntityPublicId, oldValues, newValues, result, justification,
                    cancellationToken, module, category, severity, eventType, message, errorCode, source, sysUserPublicIdOverride, usernameOverride)
                : throw new InvalidOperationException("Fallo de auditoría simulado.");
    }
}
