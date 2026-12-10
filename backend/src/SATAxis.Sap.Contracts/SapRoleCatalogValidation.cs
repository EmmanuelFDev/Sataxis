using System;
using System.Collections.Generic;
using System.Linq;

namespace SATAxis.Sap.Contracts;

/// <summary>Catálogo de nombres PFCG, separado de las asignaciones a usuarios.</summary>
public static class SapRoleCatalogValidation
{
    public const int MaximumRoles = 20_000;
    public const int MaximumCompositions = 5_000;

    public static bool IsValidName(string? name) => !string.IsNullOrWhiteSpace(name)
        && name!.Length <= 30 && name == name.Trim() && name == name.ToUpperInvariant()
        && !name.Any(char.IsControl);

    public static bool IsValid(string[]? names) => names != null && names.Length <= MaximumRoles
        && names.All(IsValidName)
        && names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Length;

    public static bool IsValidComposition(string[]? names, string[]? composites, SapRoleComposition[]? composition)
    {
        if (!IsValid(names) || !IsValid(composites) || composition == null || composition.Length > MaximumCompositions) return false;
        var edges = new HashSet<Tuple<string, string>>();
        return composition.All(edge => edge != null && IsValidName(edge.CompositeRoleName) && IsValidName(edge.ChildRoleName)
            && edges.Add(Tuple.Create(edge.CompositeRoleName, edge.ChildRoleName)));
    }

    public static bool IsConsistentComposition(string[]? names, string[]? composites, SapRoleComposition[]? composition)
    {
        if (!IsValidComposition(names, composites, composition)) return false;
        var catalog = new HashSet<string>(names!, StringComparer.Ordinal);
        var parents = new HashSet<string>(composites!, StringComparer.Ordinal);
        if (!parents.IsSubsetOf(catalog)) return false;
        // Conservar relaciones inconsistentes como evidencia, sin expandirlas ni inferir accesos.
        return composition!.All(edge => parents.Contains(edge.CompositeRoleName)
            && catalog.Contains(edge.ChildRoleName) && !parents.Contains(edge.ChildRoleName));
    }
}
