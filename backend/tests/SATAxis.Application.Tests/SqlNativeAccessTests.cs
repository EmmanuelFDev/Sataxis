using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class SqlNativeAccessTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MissingImpersonationDoesNotInvalidateNativeMutationTransaction()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var connectionString = db.Database.GetConnectionString()!;
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE dbo.Objetivo(Id int);
            CREATE USER [cuenta] WITHOUT LOGIN;
            CREATE USER [operador] WITHOUT LOGIN;
            GRANT VIEW DEFINITION TO [operador];
            GRANT CONTROL ON dbo.Objetivo TO [operador];
            """);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var identityCommand = new SqlCommand($"SELECT {SqlNativeAccessReader.PrincipalIdentitySql} FROM sys.database_principals WHERE name=N'cuenta';", connection);
        var identity = (string)(await identityCommand.ExecuteScalarAsync())!;
        var target = new SqlNativeAccessTarget("SqlObjectGrant", "dbo.Objetivo", "UPDATE", "cuenta", identity);
        await using (var impersonate = new SqlCommand("EXECUTE AS USER=N'operador';", connection))
            await impersonate.ExecuteNonQueryAsync();
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var previous = await SqlNativeAccessReader.ReadAsync(connection, transaction, target, 30, default);
            Assert.False(previous.DirectPresent);
            Assert.Null(previous.EffectivePresent);
            await using var state = new SqlCommand("SELECT CAST(XACT_STATE() AS int);", connection, transaction);
            Assert.Equal(1, await state.ExecuteScalarAsync());
            await using (var grant = new SqlCommand("GRANT UPDATE ON dbo.Objetivo TO [cuenta];", connection, transaction))
                await grant.ExecuteNonQueryAsync();
            var granted = await SqlNativeAccessReader.ReadAsync(connection, transaction, target, 30, default);
            Assert.True(granted.DirectPresent);
            Assert.Null(granted.EffectivePresent);
            Assert.Equal(1, await state.ExecuteScalarAsync());
            await transaction.RollbackAsync();
        }
        finally
        {
            if (transaction.Connection is not null) await transaction.RollbackAsync();
            await using var revert = new SqlCommand("REVERT;", connection);
            await revert.ExecuteNonQueryAsync();
        }
        await using var observer = new SqlConnection(connectionString);
        await observer.OpenAsync();
        Assert.False((await SqlNativeAccessReader.ReadAsync(observer, null, target, 30, default)).DirectPresent);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ScopedNativeInventoryFollowsStableIdentityAcrossRenameButNotRecreation()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("CREATE USER [original] WITHOUT LOGIN; CREATE USER [ajeno] WITHOUT LOGIN; CREATE ROLE [acceso]; ALTER ROLE [acceso] ADD MEMBER [original];");
        await using var connection = new SqlConnection(db.Database.GetConnectionString());
        await connection.OpenAsync();
        await using var identityCommand = new SqlCommand($"SELECT {SqlNativeAccessReader.PrincipalIdentitySql} FROM sys.database_principals WHERE name=N'original'", connection);
        var identity = (string)(await identityCommand.ExecuteScalarAsync())!;
        var configuration = System.Text.Json.JsonSerializer.Serialize(new { connectionString = db.Database.GetConnectionString(), accountSource = "Native" });
        var service = new ExternalSqlReadService();
        await db.Database.ExecuteSqlRawAsync("ALTER USER [original] WITH NAME=[renombrado];");
        var rows = await service.ReadAccessesForExternalAccountIdsAsync(configuration, [identity]);
        Assert.NotEmpty(rows);
        Assert.All(rows, row => { Assert.Equal(identity, row.ExternalAccountId); Assert.Equal("renombrado", row.UserName); });
        await db.Database.ExecuteSqlRawAsync("DROP USER [renombrado]; CREATE USER [renombrado] WITHOUT LOGIN;");
        Assert.Empty(await service.ReadAccessesForExternalAccountIdsAsync(configuration, [identity]));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CancellationAfterSqlMutationRollsBackAndDiscardsItsConnection()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var applicationName = "SATAxisCancelTest_" + Guid.NewGuid().ToString("N");
        var connectionString = new SqlConnectionStringBuilder(db.Database.GetConnectionString())
            { ApplicationName = applicationName }.ConnectionString;
        await using var observer = new SqlConnection(db.Database.GetConnectionString());
        await observer.OpenAsync();
        await using (var setup = new SqlCommand("CREATE USER [cancelado] WITHOUT LOGIN; CREATE TABLE dbo.Cancelacion(Id int);", observer))
            await setup.ExecuteNonQueryAsync();
        await using var identityCommand = new SqlCommand($"SELECT {SqlNativeAccessReader.PrincipalIdentitySql} FROM sys.database_principals WHERE name=N'cancelado';", observer);
        var identity = (string)(await identityCommand.ExecuteScalarAsync())!;
        var target = new SqlNativeAccessTarget("SqlObjectGrant", "dbo.Cancelacion", "SELECT", "cancelado", identity);
        var command = new AccessImpactService.TechnicalAccessRuntimeCommand(1, "SQL", "TechnicalPermission", 1, 1,
            "", "GRANT SELECT ON dbo.Cancelacion TO [cancelado]; WAITFOR DELAY '00:00:20';", "", "", "", "Automatic", 30, 0, "Executor");
        using var cancellation = new CancellationTokenSource();
        var execution = SqlNativeAccessExecutor.ExecuteAsync(connectionString, target, "Grant", new Dictionary<string,string>(),
            30, () => { }, _ => Task.CompletedTask, cancellation.Token, command);
        var reachedWait = false;
        try
        {
            for (var attempt = 0; attempt < 100 && !execution.IsCompleted; attempt++)
            {
                await using var pending = new SqlCommand("SELECT COUNT(*) FROM sys.dm_exec_requests r JOIN sys.dm_exec_sessions s ON s.session_id=r.session_id WHERE s.program_name=@Name AND r.wait_type=N'WAITFOR';", observer);
                pending.Parameters.Add("@Name", SqlDbType.NVarChar, 128).Value = applicationName;
                if ((int)(await pending.ExecuteScalarAsync())! > 0) { reachedWait = true; break; }
                await Task.Delay(50);
            }
        }
        finally { cancellation.Cancel(); }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => execution);
        Assert.True(reachedWait, "La prueba debe cancelar después del GRANT y durante WAITFOR.");
        Assert.False((await SqlNativeAccessReader.ReadAsync(observer, null, target, 30, default)).DirectPresent);
        await using var reopened = new SqlConnection(connectionString);
        await reopened.OpenAsync();
        await using var currentUser = new SqlCommand("SELECT USER_NAME();", reopened);
        Assert.Equal("dbo", await currentUser.ExecuteScalarAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentGrantsFixedRolesAndRecreatedObjectsKeepExactNativeAuthority()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var connectionString = db.Database.GetConnectionString()!;
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        async Task Sql(string text)
        {
            await using var command = new SqlCommand(text, connection);
            await command.ExecuteNonQueryAsync();
        }
        await Sql("CREATE USER [simultaneo] WITHOUT LOGIN; CREATE TABLE dbo.Objetivo(Id int); CREATE TABLE dbo.Ajeno(Id int); GRANT SELECT ON dbo.Ajeno TO [simultaneo];");
        await using var identityCommand = new SqlCommand($"SELECT {SqlNativeAccessReader.PrincipalIdentitySql} FROM sys.database_principals WHERE name=N'simultaneo';", connection);
        var identity = (string)(await identityCommand.ExecuteScalarAsync())!;
        var target = new SqlNativeAccessTarget("SqlObjectGrant", "dbo.Objetivo", "SELECT", "simultaneo", identity);
        var mutations = 0;
        Task<AccessImpactService.PlatformExecutionResult> Execute(string operation, Dictionary<string,string> payload)
            => SqlNativeAccessExecutor.ExecuteAsync(connectionString, target, operation, payload, 30,
                () => Interlocked.Increment(ref mutations), _ => Task.CompletedTask, CancellationToken.None);
        var results = await Task.WhenAll(Execute("Grant", new()), Execute("Grant", new()));
        Assert.All(results, result => Assert.True(result.Verified));
        Assert.Equal(1, mutations);
        var before = await SqlNativeAccessReader.ReadAsync(connection, null, target, 30, default);
        var sameState = new Dictionary<string,string>();
        Assert.False((await Execute("Grant", sameState)).Executed);
        Assert.False((await Execute("Rollback", sameState)).Executed);
        Assert.True((await SqlNativeAccessReader.ReadAsync(connection, null, target, 30, default)).DirectPresent);
        await Execute("Revoke", new());
        await Sql("ALTER ROLE db_datareader ADD MEMBER [simultaneo];");
        var fixedRole = await SqlNativeAccessReader.ReadAsync(connection, null, target, 30, default);
        Assert.False(fixedRole.DirectPresent);
        Assert.True(fixedRole.EffectivePresent);
        Assert.Contains("db_datareader", fixedRole.ViaRoles);
        await Execute("Grant", new());
        var revokePayload = new Dictionary<string,string>();
        Assert.True((await Execute("Revoke", revokePayload)).Verified);
        await Sql("DENY SELECT ON dbo.Objetivo TO [simultaneo];");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Execute("Rollback", revokePayload));
        Assert.Equal("D", (await SqlNativeAccessReader.ReadAsync(connection, null, target, 30, default)).DirectState);
        var unrelated = await SqlNativeAccessReader.ReadAsync(connection, null, target with { ResourceReference = "dbo.Ajeno" }, 30, default);
        Assert.True(unrelated.DirectPresent);
        await Sql("DROP TABLE dbo.Objetivo; CREATE TABLE dbo.Objetivo(Id int);");
        await Assert.ThrowsAsync<InvalidOperationException>(() => SqlNativeAccessReader.ReadAsync(connection, null,
            target with { ExpectedResourceIdentity = before.ResourceIdentity }, 30, default));
        await Sql("DROP USER [simultaneo]; CREATE USER [simultaneo] WITHOUT LOGIN;");
        await Assert.ThrowsAsync<InvalidOperationException>(() => SqlNativeAccessReader.ReadAsync(connection, null, target, 30, default));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task NativeRightsPreserveInheritedAccessAndRejectChangedIdentityAndUnsupportedStates()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var connectionString = db.Database.GetConnectionString()!;
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        async Task Sql(string text)
        {
            await using var command = new SqlCommand(text, connection);
            await command.ExecuteNonQueryAsync();
        }
        await Sql("""
            CREATE USER [usuario raro]];] WITHOUT LOGIN;
            CREATE ROLE [lector]; CREATE ROLE [contenedor];
            ALTER ROLE [contenedor] ADD MEMBER [lector];
            CREATE TABLE [dbo].[tabla rara]];](Id int NOT NULL, Nombre nvarchar(30));
            GRANT SELECT ON OBJECT::[dbo].[tabla rara]];] TO [contenedor];
            """);
        await using var identityCommand = new SqlCommand($"SELECT {SqlNativeAccessReader.PrincipalIdentitySql} FROM sys.database_principals WHERE name=@Name", connection);
        identityCommand.Parameters.Add("@Name", SqlDbType.NVarChar, 128).Value = "usuario raro];";
        var identity = (string)(await identityCommand.ExecuteScalarAsync())!;
        var role = new SqlNativeAccessTarget("SqlDatabaseRole", "lector", "", "usuario raro];", identity);
        var table = role with { Mechanism = "SqlObjectGrant", ResourceReference = "[dbo].[tabla rara]];]", AccessRight = "SELECT" };
        var payload = new Dictionary<string, string>();
        var mutations = 0;
        Task<AccessImpactService.PlatformExecutionResult> Execute(SqlNativeAccessTarget target, string operation)
            => SqlNativeAccessExecutor.ExecuteAsync(connectionString, target, operation, payload, 30,
                () => mutations++, _ => Task.CompletedTask, CancellationToken.None);
        Task<SqlNativeAccessObservation> Read(SqlNativeAccessTarget target)
            => SqlNativeAccessReader.ReadAsync(connection, null, target, 30, CancellationToken.None);

        Assert.False((await Read(table)).DirectPresent);
        Assert.True((await Execute(role, "Grant")).Verified);
        var inherited = await Read(table);
        Assert.False(inherited.DirectPresent);
        Assert.True(inherited.InheritedPresent);
        Assert.True(inherited.EffectivePresent);
        Assert.Contains("contenedor", inherited.ViaRoles);
        var inventory = await new ExternalSqlReadService().ReadAccessesForExternalAccountIdsAsync(
            System.Text.Json.JsonSerializer.Serialize(new { connectionString, accountSource = "Native" }), [identity]);
        Assert.Contains(inventory, row => row.AccessCode == "[dbo].[tabla rara]];]" && row.AccessRight == "SELECT"
            && !row.DirectPresent && row.InheritedPresent);
        Assert.Contains(inventory, row => row.AccessCode == "lector" && row.DirectPresent);
        Assert.True((await Execute(table, "Grant")).Verified);
        Assert.True((await Read(table)).DirectPresent);
        Assert.True((await Execute(table, "Revoke")).Verified);
        var afterRevoke = await Read(table);
        Assert.False(afterRevoke.DirectPresent);
        Assert.True(afterRevoke.EffectivePresent);
        Assert.True(afterRevoke.InheritedPresent);
        var count = mutations;
        Assert.False((await Execute(table, "Revoke")).Executed);
        Assert.Equal(count, mutations);

        Assert.True((await Execute(table, "Grant")).Verified);
        Assert.True((await Execute(table, "Rollback")).Verified);
        Assert.False((await Read(table)).DirectPresent);
        var contradictory = new AccessImpactService.TechnicalAccessRuntimeCommand(1, "Control", "TechnicalPermission", 1, 1,
            "", "", "", "SELECT 0;", "", "Automatic", 30, 0, "Executor");
        await Assert.ThrowsAsync<InvalidOperationException>(() => SqlNativeAccessExecutor.ExecuteAsync(connectionString,
            table, "Grant", payload, 30, () => mutations++, _ => Task.CompletedTask, CancellationToken.None, contradictory));
        Assert.False((await Read(table)).DirectPresent);
        await Sql("CREATE USER [visor] WITHOUT LOGIN; GRANT VIEW DEFINITION TO [visor]; EXECUTE AS USER='visor';");
        try
        {
            var withoutImpersonation = await Read(table);
            Assert.Null(withoutImpersonation.EffectivePresent);
            Assert.True(withoutImpersonation.InheritedPresent);
            Assert.False(withoutImpersonation.DirectPresent);
        }
        finally { await Sql("REVERT;"); }
        await Sql("DENY SELECT ON OBJECT::[dbo].[tabla rara]];] TO [usuario raro]];];");
        Assert.False((await Read(table)).EffectivePresent);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Execute(table, "Grant"));
        await Sql("REVOKE SELECT ON OBJECT::[dbo].[tabla rara]];] FROM [usuario raro]];]; GRANT SELECT ON OBJECT::[dbo].[tabla rara]];] TO [usuario raro]];] WITH GRANT OPTION;");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Execute(table, "Revoke"));
        await Sql("REVOKE SELECT ON OBJECT::[dbo].[tabla rara]];] FROM [usuario raro]];] CASCADE; GRANT SELECT (Nombre) ON OBJECT::[dbo].[tabla rara]];] TO [usuario raro]];];");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Execute(table, "Grant"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Execute(table with { ExpectedAccountIdentity = "otro" }, "Grant"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Execute(table with { ExpectedResourceIdentity = "otro" }, "Grant"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Execute(table with { AccessRight = "SELECT;DROP TABLE x" }, "Grant"));
        await using var context = new SqlCommand("SELECT USER_NAME();", connection);
        Assert.Equal("dbo", await context.ExecuteScalarAsync());
    }
}
