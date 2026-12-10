using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private static readonly string[] PersonnelProjectionColumns = ("__sort_id __default_last_name __default_first_name __person_id __organization_unit_id "
        + "__organization_unit_type_id __cost_center_id __position_ids __labor_role_ids legajo persona email empresa unidad_organizativa sucursal "
        + "tipo_unidad_organizativa centro_costo posicion_principal responsable_posicion_principal responsables_posiciones_laborales puesto_laboral "
        + "posiciones_laborales rol_laboral roles_laborales puesto_rol_laboral cuentas relaciones_completas estado_laboral estado alta baja").Split(' ');

    private Task<SqlProjectionSelection> PersonnelProjectionAsync(IReadOnlyDictionary<string, string> filters, CancellationToken ct)
    {
        if (filters.TryGetValue("sortBy", out var sortBy) && !string.IsNullOrWhiteSpace(sortBy)) ReportRowOrdering.EnsureSortable("ORG_PERSONNEL_BY_POSITION", sortBy.Trim());
        var aggregates = new Dictionary<string, string>
        {
            ["Personas"] = "COUNT_BIG(*)",
            ["Activas"] = "COUNT_BIG(CASE WHEN UPPER(estado_laboral) COLLATE Latin1_General_100_BIN2 IN(N'ACTIVO',N'ACTIVE') THEN 1 END)",
            ["Sucursales"] = "COUNT_BIG(DISTINCT CASE WHEN sucursal<>N'—' THEN UPPER(sucursal) COLLATE Latin1_General_100_BIN2 END)",
            ["Posiciones"] = "(SELECT COUNT_BIG(DISTINCT parts.value COLLATE Latin1_General_100_BIN2) FROM ReportRows CROSS APPLY STRING_SPLIT(__position_ids,N',') parts WHERE parts.value NOT IN(N'',N'—'))",
            ["Roles laborales"] = "(SELECT COUNT_BIG(DISTINCT parts.value COLLATE Latin1_General_100_BIN2) FROM ReportRows CROSS APPLY STRING_SPLIT(__labor_role_ids,N',') parts WHERE parts.value NOT IN(N'',N'—'))",
            ["Relación incompleta"] = "COUNT_BIG(CASE WHEN " + SqlNegativeReportValue("relaciones_completas") + " THEN 1 END)"
        };
        return StageCanonicalProjectionAsync("ORG_PERSONNEL_BY_POSITION", PersonnelProjectionColumns, PersonnelWindowsAsync(filters, ct), aggregates,
            "[__default_last_name],[__default_first_name],[__sort_id] COLLATE Latin1_General_100_BIN2", filters, ct);
    }

    private async IAsyncEnumerable<List<Dictionary<string, string>>> PersonnelWindowsAsync(IReadOnlyDictionary<string, string> filters,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var person = TryGuidFilter(filters, "person_public_id");
        var source = _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(row => !row.IsDeleted);
        if (person.HasValue) source = source.Where(row => row.PublicId == person.Value);
        var effectiveAt = ReportReadScope.EffectiveAt ?? DateTimeOffset.UtcNow;
        long cursor = 0;
        while (true)
        {
            using var budget = ReportReadBudget.Begin();
            var ids = await source.Where(row => row.Id > cursor).OrderBy(row => row.Id).Select(row => row.Id).Take(100).ToArrayAsync(ct);
            if (ids.Length == 0) yield break;
            yield return await BuildPersonnelRowsAsync(filters, null, null, int.MaxValue, ct, ids, effectiveAt);
            cursor = ids[^1];
        }
    }
}
