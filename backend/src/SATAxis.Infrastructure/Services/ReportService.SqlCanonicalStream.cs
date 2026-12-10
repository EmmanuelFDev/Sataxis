using System.Runtime.CompilerServices;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    // Cuando la presentación necesita código de dominio, SQL conserva sólo las claves
    // en su orden final. No se prepara una tabla completa de celdas antes de exportar.
    private async IAsyncEnumerable<Dictionary<string,string>> ReadCanonicalProjectionStreamAsync(SqlProjectionSelection selection,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var ownsKeys = selection.CanonicalKeysTable is null;
        var table = selection.CanonicalKeysTable ?? ReportSqlName("#CanonicalKeys_" + Guid.NewGuid().ToString("N"));
        if (ownsKeys)
        {
            await using var create = ProjectionCommand($"CREATE TABLE {table}(Ordinal bigint NOT NULL PRIMARY KEY,RowKey nvarchar(128) NOT NULL);",new Dictionary<string,object?>());
            await create.ExecuteNonQueryAsync(ct);
        }
        try
        {
            if (ownsKeys)
            {
                await using var insert = ProjectionCommand(ProjectionCte(selection)+$"INSERT INTO {table}(Ordinal,RowKey) SELECT ROW_NUMBER() OVER(ORDER BY {selection.Order}),__sort_id FROM ReportRows;",selection.Parameters);
                await insert.ExecuteNonQueryAsync(ct);
            }
            var maximumSize = Math.Clamp(selection.CanonicalWindowSize, 1, 2048);
            long cursor = 0; var size = maximumSize;
            while (true)
            {
                var rows = new List<Dictionary<string,string>>(size); long last = cursor;
                using var budget = ReportReadBudget.Begin();
                try
                {
                    await using (var command = ProjectionCommand($"SELECT TOP(@size) Ordinal,RowKey FROM {table} WHERE Ordinal>@cursor ORDER BY Ordinal;",
                        new Dictionary<string,object?>{{"@size",size},{"@cursor",cursor}}))
                    await using (var reader = await ReportReadBudget.ExecuteReaderAsync(command,ct))
                    {
                        while (await reader.ReadAsync(ct)) { last = reader.GetInt64(0); rows.Add(new(StringComparer.OrdinalIgnoreCase){{"__sort_id",reader.GetString(1)}}); }
                    }
                    if (rows.Count == 0) break;
                    await selection.PageEnricher!(rows,ct);
                }
                catch (InvalidOperationException) when (budget.WindowExceeded && size > 1)
                {
                    size = Math.Max(1,Math.Min(size,Math.Max(1,rows.Count))/2);
                    continue;
                }
                foreach (var row in rows) yield return row;
                cursor = last;
                if (budget.HasSpareCapacity) size = Math.Min(maximumSize, size * 2);
            }
        }
        finally
        {
            if (ownsKeys)
            {
                try { await using var drop = ProjectionCommand("DROP TABLE IF EXISTS "+table,new Dictionary<string,object?>()); drop.CommandTimeout = 5; await drop.ExecuteNonQueryAsync(CancellationToken.None); }
                catch { /* El rollback o cierre de conexión conserva la limpieza sin ocultar el error original. */ }
            }
        }
    }
}
