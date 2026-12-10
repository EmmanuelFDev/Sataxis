using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class SqlEntitlementContentionSqlTests
{
    private static readonly ConnectorAccessMechanismConfiguration Mechanism = new()
    {
        Kind = "SqlEntitlementTable", Schema = "dbo", Table = "PruebaAccesoConcurrente",
        AccountColumn = "UserID", AccessColumn = "RolID", ApplicationColumn = "SisID"
    };

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task MutationReadAvoidsTheSharedRangeConversionCycleWithoutBlockingPlainQueries()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var connectionString = db.Database.GetConnectionString()!;
        await CreateTableAsync(connectionString);
        var commands = SqlEntitlementTableCommands.Build(Mechanism);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var first = new SqlConnection(connectionString);
        await first.OpenAsync(timeout.Token);
        await using var transaction = (SqlTransaction)await first.BeginTransactionAsync(IsolationLevel.Serializable, timeout.Token);
        Assert.False(await ReadAsync(first, transaction, commands.MutationQuery, "persona1", timeout.Token));

        await using var second = new SqlConnection(connectionString);
        await second.OpenAsync(timeout.Token);
        await using (var plainQuery = Command(second, null, commands.Query, "persona2"))
            Assert.False(Convert.ToBoolean(await plainQuery.ExecuteScalarAsync(timeout.Token)));
        await using (var limit = new SqlCommand("SET LOCK_TIMEOUT 500;", second)) await limit.ExecuteNonQueryAsync(timeout.Token);
        await using (var competing = (SqlTransaction)await second.BeginTransactionAsync(IsolationLevel.Serializable, timeout.Token))
        {
            var blocked = await Assert.ThrowsAsync<SqlException>(() => ReadAsync(second, competing, commands.MutationQuery, "persona2", timeout.Token));
            Assert.Equal(1222, blocked.Number);
            await competing.RollbackAsync(timeout.Token);
        }
        await using (var grant = Command(first, transaction, commands.Grant, "persona1")) await grant.ExecuteNonQueryAsync(timeout.Token);
        Assert.True(await ReadAsync(first, transaction, commands.Query, "persona1", timeout.Token));
        await transaction.CommitAsync(timeout.Token);
        await GrantAsync(connectionString, commands, "persona2", timeout.Token);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ConcurrentGrantsWithoutBusinessIndexKeepExactlyOneRowPerAccess()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var connectionString = db.Database.GetConnectionString()!;
        await CreateTableAsync(connectionString);
        var commands = SqlEntitlementTableCommands.Build(Mechanism);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await Task.WhenAll(Enumerable.Range(0, 16).Select(index =>
            GrantAsync(connectionString, commands, $"persona{index % 4}", timeout.Token)));
        await using var check = new SqlConnection(connectionString);
        await check.OpenAsync(timeout.Token);
        await using var count = new SqlCommand("SELECT COUNT(*) FROM dbo.PruebaAccesoConcurrente;", check);
        Assert.Equal(4, Convert.ToInt32(await count.ExecuteScalarAsync(timeout.Token)));
        await using var duplicates = new SqlCommand("SELECT COUNT(*) FROM (SELECT UserID,RolID,SisID FROM dbo.PruebaAccesoConcurrente GROUP BY UserID,RolID,SisID HAVING COUNT(*)>1) duplicados;", check);
        Assert.Equal(0, Convert.ToInt32(await duplicates.ExecuteScalarAsync(timeout.Token)));
    }

    private static async Task CreateTableAsync(string connectionString)
    {
        await using var setup = new SqlConnection(connectionString);
        await setup.OpenAsync();
        // El destino real sólo tiene una PK artificial. No mejorar el fixture con
        // un índice de negocio que oculte el ciclo observado en SoftwareSecurity.
        await using var create = new SqlCommand("CREATE TABLE dbo.PruebaAccesoConcurrente (Id bigint IDENTITY PRIMARY KEY,UserID nvarchar(256) NOT NULL,RolID nvarchar(512) NOT NULL,SisID nvarchar(128) NOT NULL);", setup);
        await create.ExecuteNonQueryAsync();
    }

    private static async Task GrantAsync(string connectionString, SqlEntitlementTableCommands commands, string account, CancellationToken token)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var connection = new SqlConnection(connectionString);
                await connection.OpenAsync(token);
                await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, token);
                if (!await ReadAsync(connection, transaction, commands.MutationQuery, account, token))
                {
                    await using var grant = Command(connection, transaction, commands.Grant, account);
                    await grant.ExecuteNonQueryAsync(token);
                }
                Assert.True(await ReadAsync(connection, transaction, commands.Query, account, token));
                await transaction.CommitAsync(token);
                return;
            }
            catch (SqlException error) when (error.Number == 1205 && attempt < 4)
            {
                // SQL revirtió a la víctima. Rehacer la transacción completa, nunca sólo el INSERT.
                await Task.Delay(TimeSpan.FromMilliseconds(20 * (attempt + 1)), token);
            }
        }
    }

    private static async Task<bool> ReadAsync(SqlConnection connection, SqlTransaction? transaction, string sql, string account, CancellationToken token)
    {
        await using var query = Command(connection, transaction, sql, account);
        return Convert.ToBoolean(await query.ExecuteScalarAsync(token));
    }

    private static SqlCommand Command(SqlConnection connection, SqlTransaction? transaction, string sql, string account)
    {
        var command = new SqlCommand(sql, connection, transaction) { CommandTimeout = 10 };
        command.Parameters.Add("@ResolvedAccountName", SqlDbType.NVarChar, 256).Value = account;
        command.Parameters.Add("@ResourceExternalReference", SqlDbType.NVarChar, 512).Value = "permiso";
        command.Parameters.Add("@ExternalApplicationIdentifier", SqlDbType.NVarChar, 128).Value = "aplicacion";
        return command;
    }
}
