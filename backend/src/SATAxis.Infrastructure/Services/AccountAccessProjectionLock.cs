using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

/// <summary>Serializa las escrituras breves de acceso vigente de una Cuenta.</summary>
internal sealed class AccountAccessProjectionLock : IAsyncDisposable
{
    private readonly SqlConnection _connection;
    private readonly string _resource;

    private AccountAccessProjectionLock(SqlConnection connection, string resource)
    {
        _connection = connection;
        _resource = resource;
    }

    internal static async Task<AccountAccessProjectionLock?> AcquireAsync(
        SataxisDbContext db, long accountId, CancellationToken cancellationToken)
    {
        if (!db.Database.IsSqlServer()) return null;
        if (accountId <= 0) throw new ArgumentOutOfRangeException(nameof(accountId));
        var connectionString = new SqlConnectionStringBuilder(db.Database.GetConnectionString()) { Pooling = false };
        var connection = new SqlConnection(connectionString.ConnectionString);
        var resource = $"SATAxis:AccountAccess:{accountId}";
        try
        {
            await connection.OpenAsync(cancellationToken);
            await ReserveAsync(connection, null, resource, accountId, cancellationToken);
            return new AccountAccessProjectionLock(connection, resource);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    internal static Task AcquireInTransactionAsync(SataxisDbContext db, long accountId, CancellationToken ct)
    {
        if (!db.Database.IsSqlServer()) return Task.CompletedTask;
        if (accountId <= 0) throw new ArgumentOutOfRangeException(nameof(accountId));
        var transaction = db.Database.CurrentTransaction ?? throw new InvalidOperationException(
            "La reserva de la proyección requiere una transacción activa.");
        return ReserveAsync((SqlConnection)db.Database.GetDbConnection(), (SqlTransaction)transaction.GetDbTransaction(),
            $"SATAxis:AccountAccess:{accountId}", accountId, ct);
    }

    private static async Task ReserveAsync(SqlConnection connection, SqlTransaction? transaction, string resource,
        long accountId, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandTimeout = 330;
        command.CommandText = "DECLARE @result int; EXEC @result = sys.sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = @owner, @LockTimeout = 300000; SELECT @result;";
        command.Parameters.Add(new SqlParameter("@owner", SqlDbType.VarChar, 16) { Value = transaction is null ? "Session" : "Transaction" });
        command.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = resource });
        var result = Convert.ToInt32(await command.ExecuteScalarAsync(ct));
        if (result < 0)
            throw new InvalidOperationException($"No se pudo reservar la Cuenta {accountId} para actualizar accesos (código {result}).");
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await using var command = _connection.CreateCommand();
            command.CommandText = "EXEC sys.sp_releaseapplock @Resource = @resource, @LockOwner = 'Session';";
            command.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = _resource });
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }
        finally
        {
            await _connection.DisposeAsync();
        }
    }
}
