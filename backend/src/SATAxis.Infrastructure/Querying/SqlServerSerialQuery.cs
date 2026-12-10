using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace SATAxis.Infrastructure.Querying;

/// <summary>Lecturas escalares cuyos planes paralelos se atascaron en la medición del pendiente 73.</summary>
internal static class SqlServerSerialQuery
{
    internal static async Task<List<T>> ListAsync<T>(DbContext db, IQueryable<T> query,
        CancellationToken ct, bool recompile = false)
    {
        if (!db.Database.IsSqlServer()) return await query.ToListAsync(ct);
        await using var template = query.CreateDbCommand();
        var sql = template.CommandText;
        // Se conserva el SQL y los parámetros producidos por EF. El hint sólo alcanza esta sentencia.
        var parameters = template.Parameters.Cast<DbParameter>().ToArray();
        template.Parameters.Clear();
        // SqlQueryRaw usa formato compuesto aun con DbParameter. Las llaves ya son
        // SQL literal (por ejemplo JSON), no posiciones que deba sustituir EF.
        var hint = recompile ? "\nOPTION (MAXDOP 1, RECOMPILE)" : "\nOPTION (MAXDOP 1)";
        var format = sql.TrimEnd().TrimEnd(';').Replace("{", "{{").Replace("}", "}}") + hint;
        return await db.Database.SqlQueryRaw<T>(format, parameters)
            .ToListAsync(ct);
    }

    internal static async Task<int> CountAsync<T>(DbContext db, IQueryable<T> query, CancellationToken ct)
    {
        if (!db.Database.IsSqlServer()) return await query.CountAsync(ct);
        // EF conserva DISTINCT y los filtros al producir el agregado. No se envuelven
        // proyecciones de entidades con nombres de columna repetidos en otra SELECT.
        var counts = await ListAsync(db, query.GroupBy(_ => 1)
            .Select(group => new CountResult { Value = group.Count() }), ct);
        return counts.Count == 0 ? 0 : counts.Single().Value;
    }

    private sealed class CountResult
    {
        public int Value { get; set; }
    }
}
