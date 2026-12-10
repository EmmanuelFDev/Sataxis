using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Sap.Contracts;

namespace SATAxis.Infrastructure.Services.Sap;

internal static class SapRoleObservedAccess
{
    internal const string ReviewInheritance = "La evidencia sólo contiene herencia informativa. No revocar directamente el rol heredado ni retirar su compuesto como sustitución.";

    internal static bool IsIndirect(string source) => source is "SapRoleCompositeAssignment" or "SapRoleMixedAssignment";
    internal static bool IsInheritedOnly(string source) => source == "SapRoleCompositeAssignment";

    internal static IReadOnlyDictionary<(long RunId, long? AccountId, string Composite), string> CompositeInformation(
        IEnumerable<DetectedTechnicalAccess> accesses)
    {
        var children = new List<(long RunId, long? AccountId, SapRoleInheritanceEvidence Origin)>();
        foreach (var access in accesses.Where(x => x.AccountId.HasValue
                     && (x.TechnicalRoleId.HasValue || x.TechnicalPermissionId.HasValue) && IsIndirect(x.Source)))
        {
            using var raw = JsonDocument.Parse(access.RawJson);
            using var evidence = JsonDocument.Parse(raw.RootElement.GetProperty("evidence").GetString()!);
            if (evidence.RootElement.GetProperty("compositionResolution").GetString() != "Resolved") continue;
            foreach (var origin in evidence.RootElement.GetProperty("inheritedFrom").Deserialize<SapRoleInheritanceEvidence[]>() ?? [])
                children.Add((access.ConnectorRunId, access.AccountId, origin));
        }
        return children.GroupBy(x => (x.RunId, x.AccountId, x.Origin.CompositeRoleName))
            .ToDictionary(group => group.Key, group =>
                $"Herencia informativa del compuesto {group.Key.CompositeRoleName}: "
                + string.Join("; ", group.Select(x => $"{x.Origin.RoleName} ({x.Origin.ValidFrom}–{x.Origin.ValidTo})")
                    .Distinct().OrderBy(x => x, StringComparer.Ordinal))
                + ". La herencia no se evalúa como asignación directa ni autoriza revocar estos hijos.");
    }

    internal static async Task<bool> HasInheritedOnlyOriginAsync(SataxisDbContext db, AccessRemediationTask task,
        CertificationItem? item, AccessDeviation? deviation, CancellationToken ct)
    {
        if (item is not null)
        {
            var sources = string.IsNullOrWhiteSpace(item.ObservedAccessSourcesJson) ? []
                : JsonSerializer.Deserialize<CertificationObservedSource[]>(item.ObservedAccessSourcesJson) ?? [];
            if (sources.Any(x => IsInheritedOnly(x.SourceType))) return true;
            var runIds = sources.Select(x => x.ConnectorRunId).OfType<long>().Distinct().ToArray();
            // La etiqueta congelada no puede ocultar la procedencia de la evidencia persistida.
            if (await db.DetectedTechnicalAccesses.AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
                && runIds.Contains(x.ConnectorRunId) && x.AccountId == task.AccountId
                && x.TechnicalRoleId == task.TechnicalRoleId && x.TechnicalPermissionId == task.TechnicalPermissionId
                && x.Source == "SapRoleCompositeAssignment", ct)) return true;
        }
        if (deviation?.AccessReconciliationRunId is not { } reconciliationId) return false;
        return await (from result in db.AccessReconciliationResults.AsNoTracking().IgnoreQueryFilters()
            join access in db.DetectedTechnicalAccesses.AsNoTracking().IgnoreQueryFilters()
                on result.DetectedTechnicalAccessId equals access.Id
            where !result.IsDeleted && !access.IsDeleted && result.AccessReconciliationRunId == reconciliationId
                && result.AccountId == task.AccountId && result.TechnicalRoleId == task.TechnicalRoleId
                && result.TechnicalPermissionId == task.TechnicalPermissionId
                && access.Source == "SapRoleCompositeAssignment"
            select result.Id).AnyAsync(ct);
    }

    internal static string Describe(DetectedTechnicalAccess access)
    {
        if (!IsIndirect(access.Source)) return "SAP informó una asignación directa vigente.";
        using var document = JsonDocument.Parse(access.RawJson);
        using var evidence = JsonDocument.Parse(document.RootElement.GetProperty("evidence").GetString()!);
        if (evidence.RootElement.GetProperty("compositionResolution").GetString() != "Resolved")
            throw new InvalidOperationException("La procedencia compuesta SAP no quedó resuelta en esta captura.");
        var parents = evidence.RootElement.GetProperty("inheritedFrom").Deserialize<SapRoleInheritanceEvidence[]>() ?? [];
        var origins = string.Join("; ", parents.Select(x => $"{x.CompositeRoleName} ({x.ValidFrom}–{x.ValidTo})"));
        var kind = access.Source == "SapRoleMixedAssignment" ? "Asignación directa SAP vigente." : "Sin asignación directa SAP vigente.";
        return $"{kind} Herencia informativa desde: {origins}. La evaluación sólo considera asignaciones directas; conserva los compuestos y sus hijos.";
    }
}
