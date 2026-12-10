using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.TestData.Sets.Shared;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveConnector")]
    public async Task AuthorizationCredentialsArePortableAndRestoredAcrossAllSetLifecyclesSql()
    {
        foreach (var setIdentifier in new[] { "default", "Demo", "PR2" })
        {
            const string prefix = "SATAxisDemoOriginTest_";
            var databaseName = prefix + Guid.NewGuid().ToString("N");
            var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder
            {
                DataSource = "localhost", InitialCatalog = databaseName,
                IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10
            };
            var interceptor = new BeforeCredentialResetInterceptor();
            var options = new DbContextOptionsBuilder<SataxisDbContext>()
                .UseSqlServer(connection.ConnectionString, sql => sql.CommandTimeout(120)
                    .MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
                .AddInterceptors(interceptor).Options;
            try
            {
                await using var fixture = await TestFixture.CreateAsync(databaseOptions: options, includeDemo: true);
                var db = fixture.Db;
                var adminHash = await db.SysUsers.Where(x => x.Username == "admin").Select(x => x.PasswordHash).SingleAsync();
                var history = new AuditLog
                {
                    Action = "UnrelatedAuthorizationCredentialHistory", Message = "Historia ajena al set",
                    CorrelationId = Guid.NewGuid().ToString("D")
                };
                db.AuditLogs.Add(history);
                await db.SaveChangesAsync();
                var historyId = history.Id;
                var historyVersion = history.RowVersion.ToArray();
                await fixture.TestData.LoadAsync("Carga de credenciales portátiles", setIdentifier: setIdentifier);
                var publicIds = await AssertPortableAuthorizationUsersAsync(db);
                var accountIds = await db.Accounts.OrderBy(x => x.PublicId).Select(x => x.PublicId).ToArrayAsync();

                // El set ya completo debe recuperar credenciales y nombres editados.
                var users = await db.SysUsers.Where(x => publicIds.Contains(x.PublicId)).ToArrayAsync();
                foreach (var user in users)
                {
                    user.Username = "usuario.editado." + user.Id;
                    user.PasswordHash = new Pbkdf2PasswordHasher().HashPassword("OtraClaveDePrueba123!");
                    user.MustChangePassword = true;
                }
                await db.SaveChangesAsync();
                var concurrentUserId = users[0].Id;
                var loginAt = DateTimeOffset.UtcNow.AddMinutes(-1);
                interceptor.BeforeReset = async () =>
                {
                    // Otra conexión cambia la misma fila después de su lectura:
                    // el reintento debe conservar el inicio de sesión y sus contadores.
                    await using var concurrent = new SataxisDbContext(options);
                    await concurrent.SysUsers.Where(x => x.Id == concurrentUserId).ExecuteUpdateAsync(update => update
                        .SetProperty(x => x.LastLoginAt, loginAt)
                        .SetProperty(x => x.FailedLoginAttempts, 2));
                };
                await fixture.TestData.LoadAsync("Restablecimiento con inicio de sesión concurrente", setIdentifier: setIdentifier);
                Assert.Null(interceptor.BeforeReset);
                Assert.Equal(1, interceptor.Invocations);
                Assert.Equal(2, interceptor.ResetSaveAttempts);
                Assert.Equal(publicIds, await AssertPortableAuthorizationUsersAsync(db));
                var concurrentUser = await db.SysUsers.AsNoTracking().SingleAsync(x => x.Id == concurrentUserId);
                Assert.Equal(loginAt, concurrentUser.LastLoginAt);
                Assert.Equal(2, concurrentUser.FailedLoginAttempts);

                var versions = await db.SysUsers.AsNoTracking().Where(x => publicIds.Contains(x.PublicId))
                    .OrderBy(x => x.Username).Select(x => x.RowVersion).ToArrayAsync();
                await fixture.TestData.LoadAsync("Repetición sin cambios de credenciales", setIdentifier: setIdentifier);
                var repeatedVersions = await db.SysUsers.AsNoTracking().Where(x => publicIds.Contains(x.PublicId))
                    .OrderBy(x => x.Username).Select(x => x.RowVersion).ToArrayAsync();
                for (var i = 0; i < versions.Length; i++) Assert.Equal(versions[i], repeatedVersions[i]);
                Assert.Equal(accountIds, await db.Accounts.OrderBy(x => x.PublicId).Select(x => x.PublicId).ToArrayAsync());

                await fixture.TestData.DeactivateAsync("Desactivación antes de recuperar la contraseña", setIdentifier: setIdentifier);
                db.ChangeTracker.Clear();
                var inactiveUser = await db.SysUsers.SingleAsync(x => x.Id == concurrentUserId);
                inactiveUser.PasswordHash = new Pbkdf2PasswordHasher().HashPassword("OtraClaveDePrueba123!");
                await db.SaveChangesAsync();
                var reactivated = await fixture.TestData.LoadAsync("Recarga del set inactivo", setIdentifier: setIdentifier);
                Assert.True(reactivated.IsActive);
                Assert.Equal(publicIds, await AssertPortableAuthorizationUsersAsync(db));

                await fixture.TestData.RemoveAsync("Retiro de usuarios del set", setIdentifier: setIdentifier);
                Assert.Empty(await db.SysUsers.IgnoreQueryFilters().AsNoTracking().Where(x => publicIds.Contains(x.PublicId)).ToArrayAsync());
                Assert.Equal(adminHash, await db.SysUsers.AsNoTracking().Where(x => x.Username == "admin").Select(x => x.PasswordHash).SingleAsync());
                var preservedHistory = await db.AuditLogs.AsNoTracking().SingleAsync(x => x.Id == historyId);
                Assert.Equal(historyVersion, preservedHistory.RowVersion);
                Assert.Equal(history.Message, preservedHistory.Message);
                Assert.Equal(history.CorrelationId, preservedHistory.CorrelationId);
                await fixture.TestData.LoadAsync("Recarga portable sin perfiles de credenciales", setIdentifier: setIdentifier);
                Assert.Equal(publicIds, await AssertPortableAuthorizationUsersAsync(db));
                Assert.Equal(adminHash, await db.SysUsers.AsNoTracking().Where(x => x.Username == "admin").Select(x => x.PasswordHash).SingleAsync());
                preservedHistory = await db.AuditLogs.AsNoTracking().SingleAsync(x => x.Id == historyId);
                Assert.Equal(historyVersion, preservedHistory.RowVersion);
                Assert.Equal(history.Message, preservedHistory.Message);
                Assert.Equal(history.CorrelationId, preservedHistory.CorrelationId);
            }
            finally
            {
                if (!databaseName.StartsWith(prefix, StringComparison.Ordinal)
                    || !Guid.TryParseExact(databaseName[prefix.Length..], "N", out _))
                    throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba.");
                await using var cleanup = new SataxisDbContext(options);
                await cleanup.Database.EnsureDeletedAsync();
            }
        }
    }

    private static async Task<Guid[]> AssertPortableAuthorizationUsersAsync(SataxisDbContext db)
    {
        var expectedRoleByUsername = AccessAdministrationTestData.BuiltInRoleUsers
            .ToDictionary(x => x.Username, x => x.RoleCode, StringComparer.OrdinalIgnoreCase);
        expectedRoleByUsername["macosta"] = SysRoleCodes.Certifier;
        expectedRoleByUsername["jgarcia"] = SysRoleCodes.AreaManager;
        expectedRoleByUsername["aprobadorcambios"] = "SATAXIS_TEST_ACCESS_APPROVER";
        var usernames = expectedRoleByUsername.Keys.ToArray();
        var users = await db.SysUsers.AsNoTracking().Include(x => x.Person)
            .Where(x => usernames.Contains(x.Username))
            .OrderBy(x => x.Username).ToArrayAsync();
        Assert.Equal(expectedRoleByUsername.Count, users.Length);
        Assert.Equal("Juan García", users.Single(x => x.Username == "jgarcia").Person!.FullName);
        Assert.Equal("María Acosta", users.Single(x => x.Username == "macosta").Person!.FullName);
        Assert.All(users.Where(x => x.Username != "jgarcia" && x.Username != "macosta"), user =>
            Assert.Null(user.PersonId));
        var hasher = new Pbkdf2PasswordHasher();
        Assert.All(users, user =>
        {
            Assert.True(user.IsActive);
            Assert.False(user.MustChangePassword);
            Assert.True(hasher.VerifyPassword("novasys123", user.PasswordHash));
            Assert.NotEqual("novasys123", user.PasswordHash);
        });
        var assignments = await (
                from assignment in db.SysUserRoles.AsNoTracking()
                join user in db.SysUsers.AsNoTracking() on assignment.SysUserId equals user.Id
                join role in db.SysRoles.AsNoTracking() on assignment.SysRoleId equals role.Id
                where usernames.Contains(user.Username)
                select new { user.Username, role.Code })
            .ToListAsync();
        Assert.All(expectedRoleByUsername, expected =>
            Assert.Contains(assignments, actual => actual.Username == expected.Key && actual.Code == expected.Value));
        return users.Select(x => x.PublicId).ToArray();
    }

    private sealed class BeforeCredentialResetInterceptor : SaveChangesInterceptor
    {
        public Func<Task>? BeforeReset { get; set; }
        public int Invocations { get; private set; }
        public int ResetSaveAttempts { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var writingPassword = eventData.Context!.ChangeTracker.Entries<SysUser>()
                .Any(entry => entry.Property(x => x.PasswordHash).IsModified);
            if (writingPassword && (BeforeReset is not null || Invocations > 0)) ResetSaveAttempts++;
            if (writingPassword && BeforeReset is { } beforeReset)
            {
                BeforeReset = null;
                Invocations++;
                await beforeReset();
            }
            return result;
        }
    }
}
