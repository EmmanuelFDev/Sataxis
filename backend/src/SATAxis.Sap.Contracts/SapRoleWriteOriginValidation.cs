using System;
using System.Collections.Generic;
using System.Linq;

namespace SATAxis.Sap.Contracts;

/// <summary>Impide reenviar como directas asignaciones cuya composición aún no administra el escritor.</summary>
public static class SapRoleWriteOriginValidation
{
    public static string ValidateComposition(SapRoleAssignment[] current, SapRoleAssignment[] proposed,
        SapRoleAssignmentOrigin[]? origins, string? expectedFingerprint, string[]? names, string[]? compositeNames, SapRoleComposition[]? composition)
    {
        if (!SapRoleCatalogValidation.IsValidComposition(names, compositeNames, composition)) return "IncompleteCompositionRead";
        if (string.IsNullOrEmpty(expectedFingerprint)) return "UnsupportedCompositeRole";
        if (expectedFingerprint != SapRoleCompositionExpansion.Fingerprint(names!, compositeNames!, composition!)) return "ConcurrentCompositionChange";
        if (!SapRoleInventoryReadValidation.HasConsistentOrigins(current, origins)) return "ConcurrentRoleChange";
        if (!SapRoleCompositionExpansion.HasMatchingOrigins(current, origins)) return "UnresolvedAssignmentOrigin";
        var error = SapRoleCompositionExpansion.Prepare(current, proposed, names, compositeNames, composition, out var expanded, out _);
        if (error != "") return error;
        return SapRoleAssignmentValidation.AreEquivalent(expanded, proposed) ? "" : "InvalidCompositeProposal";
    }

    public static string Validate(SapRoleAssignment[] current, SapRoleAssignment[] proposed,
        SapRoleAssignmentOrigin[]? origins, string[]? compositeNames)
    {
        if (!SapRoleInventoryReadValidation.HasConsistentOrigins(current, origins)) return "ConcurrentRoleChange";
        if (!SapRoleAssignmentValidation.IsValidSet(proposed) || !SapRoleCatalogValidation.IsValid(compositeNames)) return "IncompleteRoleTypeRead";
        if (origins!.Any(x => x.CompositeFlag != "" || x.ExcludedFlag != "")) return "UnresolvedAssignmentOrigin";
        var composites = new HashSet<string>(compositeNames!, StringComparer.OrdinalIgnoreCase);
        if (current.Concat(proposed).Any(x => composites.Contains(x.RoleName))) return "UnsupportedCompositeRole";
        return "";
    }
}
