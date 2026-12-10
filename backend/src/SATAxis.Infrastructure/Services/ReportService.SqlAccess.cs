using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    // El cálculo combina varias relaciones del mismo conjunto. Mantener un
    // máximo explícito evita repetir miles de ventanas excesivamente pequeñas.
    private const long AccessReadWindowBytes = 64L * 1024 * 1024;
    private static readonly string[] AccessProjectionColumns = ("__sort_id __person_id __account_id __application_ids __default_phase __default_account_username "
        + "persona legajo email cuenta dominio plataforma_tecnica aplicacion "
        + "privilegiada tecnica huerfana estado tipo ultimo_login vence origen esperado_calculado_al roles_esperados permisos_esperados roles_observados "
        + "permisos_observados roles permisos comparacion_accesos estado_evidencia evidencia_desde evidencia_fecha evidencia").Split(' ');

    private Task<SqlProjectionSelection> AccessProjectionAsync(string code, IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        var ordering = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in new[] { "sortBy", "sortDir" }) if (filters.TryGetValue(key, out var value)) ordering[key] = value;
        var aggregates = new Dictionary<string, string>
        {
            ["Filas"] = "COUNT_BIG(*)",
            ["Identidades"] = "COUNT_BIG(DISTINCT NULLIF(__person_id,N''))", ["Cuentas"] = "COUNT_BIG(DISTINCT NULLIF(__account_id,N''))",
            ["Privilegiadas"] = "COUNT_BIG(CASE WHEN " + SqlPositiveReportValue("privilegiada") + " THEN 1 END)",
            ["Plataformas Técnicas"] = "COUNT_BIG(DISTINCT CASE WHEN " + ReportSqlValue("plataforma_tecnica") + "<>N'—' THEN UPPER(plataforma_tecnica) COLLATE Latin1_General_100_BIN2+NCHAR(31) END)"
        };
        // Las Cuentas mantienen primero el orden canónico Username/Id. Las
        // necesidades sin Cuenta reciben un desempate explícito y estable;
        // no dependen del orden incidental de un HashSet de otro lote.
        var order = "TRY_CONVERT(int,__default_phase),__default_account_username COLLATE DATABASE_DEFAULT,__sort_id COLLATE Latin1_General_100_BIN2";
        var selected = ReadSelectedColumns(filters);
        var stored = AccessProjectionColumns;
        if (selected.Count > 0 && selected.All(column => AccessProjectionColumns.Contains(column, StringComparer.OrdinalIgnoreCase)))
        {
            var needed = selected.Concat(["__sort_id", "__person_id", "__account_id", "__default_phase",
                "__default_account_username", "privilegiada", "plataforma_tecnica"])
                .Append(filters.GetValueOrDefault("sortBy", "")).ToHashSet(StringComparer.OrdinalIgnoreCase);
            stored = AccessProjectionColumns.Where(needed.Contains).ToArray();
        }
        return StageCanonicalProjectionAsync("ACCESS_BY_PERSON", AccessProjectionColumns, AccessWindowsAsync(filters, from, to, ct),
            aggregates, order, ordering, ct, maximumBatchRows: 1024, storedColumns: stored);
    }

    private async IAsyncEnumerable<List<Dictionary<string, string>>> AccessWindowsAsync(IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? from, DateTimeOffset? to, [EnumeratorCancellation] CancellationToken ct)
    {
        var personId = TryGuidFilter(filters, "person_public_id");
        // La conexión conserva el mismo Snapshot durante toda la proyección.
        // Compartir sólo claves entre ventanas, con capacidad fija por lectura.
        var roleExpansions = new ReportRoleExpansionCache();
        var targets = new ReportAccessTargetCache();
        var people = _db.Persons.AsNoTracking().IgnoreQueryFilters();
        if (personId.HasValue) people = people.Where(person => person.PublicId == personId.Value);
        await foreach (var rows in CanonicalRootWindowsAsync(people,
            ids => BuildAccessRowsAsync(filters, from, to, int.MaxValue, ct, ids, roleExpansions: roleExpansions, targetCache: targets), ct, AccessReadWindowBytes)) yield return rows;
        if (personId.HasValue) yield break;
        var orphans = _db.Accounts.AsNoTracking().IgnoreQueryFilters().Where(account => !account.IsDeleted && !account.PersonId.HasValue);
        await foreach (var rows in CanonicalRootWindowsAsync(orphans,
            ids => BuildAccessRowsAsync(filters, from, to, int.MaxValue, ct, orphanAccountIds: ids, roleExpansions: roleExpansions, targetCache: targets), ct, AccessReadWindowBytes)) yield return rows;
    }
}
