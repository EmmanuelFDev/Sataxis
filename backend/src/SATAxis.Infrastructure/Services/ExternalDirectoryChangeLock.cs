using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Common;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

// El lock pertenece a la conexión SQL y abarca hasta la emisión de sesión o el commit.
// Compartido para ingresos; exclusivo para publicar una configuración técnica nueva.
internal sealed class ExternalDirectoryChangeLock : IAsyncDisposable
{
    private const string Resource = "SATAxis.ExternalDirectory";
    private static readonly SemaphoreSlim LocalLock = new(1, 1);
    private readonly SataxisDbContext _db;
    private readonly bool _sql;

    private ExternalDirectoryChangeLock(SataxisDbContext db, bool sql) { _db = db; _sql = sql; }

    internal static async Task<ExternalDirectoryChangeLock> AcquireAsync(SataxisDbContext db, bool write, CancellationToken token)
    {
        if (!db.Database.IsSqlServer())
        {
            if (!await LocalLock.WaitAsync(write ? 30_000 : 0, token)) throw Unavailable(write);
            return new(db, false);
        }
        await db.Database.OpenConnectionAsync(token);
        try
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = "DECLARE @result int; EXEC @result=sys.sp_getapplock @Resource=@resource, @LockMode=@mode, @LockOwner='Session', @LockTimeout=@timeout; SELECT @result;";
            var resource = command.CreateParameter(); resource.ParameterName = "@resource"; resource.Value = Resource; command.Parameters.Add(resource);
            var mode = command.CreateParameter(); mode.ParameterName = "@mode"; mode.Value = write ? "Exclusive" : "Shared"; command.Parameters.Add(mode);
            var timeout = command.CreateParameter(); timeout.ParameterName = "@timeout"; timeout.Value = write ? 60_000 : 0; command.Parameters.Add(timeout);
            command.CommandTimeout = 65;
            if (Convert.ToInt32(await command.ExecuteScalarAsync(token)) < 0) throw Unavailable(write);
            return new(db, true);
        }
        catch { await db.Database.CloseConnectionAsync(); throw; }
    }

    private static Exception Unavailable(bool write) => write
        ? new ResourceVersionConflictException("Hay ingresos o cambios AD en curso. Intente guardar nuevamente en unos momentos.")
        : new UnauthorizedAccessException("El inicio de sesión mediante Active Directory no está disponible mientras se actualiza el Directorio externo. Intente nuevamente en unos momentos.");

    internal static async Task EnsureHeldAsync(SataxisDbContext db, bool write, CancellationToken token)
    {
        if (!db.Database.IsSqlServer()) return;
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SELECT APPLOCK_MODE('public', 'SATAxis.ExternalDirectory', 'Session');";
        var mode = Convert.ToString(await command.ExecuteScalarAsync(token));
        if (mode != "Exclusive" && (write || mode != "Shared")) throw Unavailable(write);
    }

    public async ValueTask DisposeAsync()
    {
        if (!_sql) { LocalLock.Release(); return; }
        try
        {
            if (_db.Database.GetDbConnection().State != ConnectionState.Open) return;
            await using var command = _db.Database.GetDbConnection().CreateCommand();
            command.Transaction = _db.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = "EXEC sys.sp_releaseapplock @Resource='SATAxis.ExternalDirectory', @LockOwner='Session';";
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }
        finally { await _db.Database.CloseConnectionAsync(); }
    }
}
