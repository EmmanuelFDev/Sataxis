using System;
using System.Collections.Generic;
using System.Linq;

namespace SATAxis.Sap.Contracts;

/// <summary>Correlaciona evidencia leída; no crea accesos esperados ni autoriza cambios.</summary>
public static class SapRoleInheritanceResolver
{
    public static string Resolve(SapRoleAssignment[] roles, SapRoleAssignmentOrigin[]? origins,
        string[]? names, string[]? composites, SapRoleComposition[]? composition,
        out SapRoleInheritanceEvidence[] evidence, out string fingerprint)
    {
        evidence = Array.Empty<SapRoleInheritanceEvidence>(); fingerprint = "";
        if (!SapRoleCompositionExpansion.HasMatchingOrigins(roles, origins)) return "UnresolvedAssignmentOrigin";
        var parents = new HashSet<string>(composites ?? Array.Empty<string>(), StringComparer.Ordinal);
        if (!roles.Any(row => row.OriginFlag == "C" || parents.Contains(row.RoleName))) return "NotRequired";
        var error = SapRoleCompositionExpansion.Prepare(roles, roles, names, composites, composition, out _, out var catalogFingerprint);
        if (error != "") return error;
        var catalog = new HashSet<string>(names!, StringComparer.Ordinal);
        if (roles.Any(row => !catalog.Contains(row.RoleName))) return "IncompleteCompositionRead";
        var edges = composition!.ToLookup(edge => edge.CompositeRoleName, StringComparer.Ordinal);
        var result = new List<SapRoleInheritanceEvidence>();
        foreach (var parent in roles.Where(row => row.OriginFlag == "" && parents.Contains(row.RoleName)))
        foreach (var edge in edges[parent.RoleName])
        {
            // Varios padres pueden justificar la misma fila C; limitar también esa multiplicación.
            if (result.Count >= SapRoleAssignmentValidation.MaximumAssignments) return "TooManyInheritanceOrigins";
            result.Add(new SapRoleInheritanceEvidence { RoleName = edge.ChildRoleName, CompositeRoleName = parent.RoleName,
                ValidFrom = parent.ValidFrom, ValidTo = parent.ValidTo });
        }
        evidence = result.OrderBy(row => row.RoleName, StringComparer.Ordinal).ThenBy(row => row.ValidFrom, StringComparer.Ordinal)
            .ThenBy(row => row.ValidTo, StringComparer.Ordinal).ThenBy(row => row.CompositeRoleName, StringComparer.Ordinal).ToArray();
        fingerprint = catalogFingerprint;
        return "Resolved";
    }
}
