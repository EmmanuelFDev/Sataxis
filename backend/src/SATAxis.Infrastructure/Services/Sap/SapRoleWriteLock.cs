using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services.Sap;

/// <summary>Exclusión entre procesos de la misma instalación; no bloquea administradores SAP.</summary>
internal sealed class SapRoleWriteLock(SqlConnection connection, string resource) : IAsyncDisposable
{
    internal static async Task<SapRoleWriteLock?> TryAcquireAsync(SataxisDbContext db, string client, string accountName, CancellationToken token)
    {
        if (!db.Database.IsSqlServer()) throw new InvalidOperationException("La escritura SAP requiere exclusión mediante SQL Server.");
        if (client.Length != 3 || client.Any(c => c < '0' || c > '9') || string.IsNullOrWhiteSpace(accountName)
            || accountName.Length > 12 || accountName != accountName.Trim() || accountName.Any(char.IsControl))
            throw new ArgumentException("El mandante o la Cuenta SAP no son válidos para reservar la escritura.");
        // No usar IDs de Conector/Conexión: dos definiciones pueden apuntar al mismo SAP.
        // Alcance conservador: el mismo nombre/mandante también se serializa entre sistemas distintos.
        var resource = "SATAxis:SapRoles:" + client + ":" + accountName.ToUpperInvariant();
        var settings = new SqlConnectionStringBuilder(db.Database.GetConnectionString())
            { Pooling = false, Enlist = false, ConnectRetryCount = 0 };
        var connection = new SqlConnection(settings.ConnectionString);
        try
        {
            await connection.OpenAsync(token);
            await using var command = connection.CreateCommand();
            command.CommandTimeout = 15;
            command.CommandText = "DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=@resource, @LockMode='Exclusive', @LockOwner='Session', @LockTimeout=0; SELECT @r;";
            command.Parameters.Add("@resource", SqlDbType.NVarChar, 255).Value = resource;
            var result = Convert.ToInt32(await command.ExecuteScalarAsync(token));
            if (result == -1) { await connection.DisposeAsync(); return null; }
            if (result < 0) throw new InvalidOperationException("No se pudo reservar la Cuenta para escribir en SAP.");
            return new(connection, resource);
        }
        catch { await connection.DisposeAsync(); throw; }
    }

    internal async Task EnsureHeldAsync(CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT APPLOCK_MODE('public', @resource, 'Session');";
        command.Parameters.Add("@resource", SqlDbType.NVarChar, 255).Value = resource;
        if (!string.Equals(await command.ExecuteScalarAsync(token) as string, "Exclusive", StringComparison.Ordinal))
            throw new InvalidOperationException("Se perdió la reserva de escritura SAP.");
    }

    // Pooling=false: cerrar la conexión termina la sesión que posee el bloqueo.
    public ValueTask DisposeAsync() => connection.DisposeAsync();
}
