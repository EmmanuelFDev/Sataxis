using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace SATAxis.Sap.Contracts;

/// <summary>Calcula las filas C de PFCG sin convertirlas en asignaciones directas ni fusionar vigencias.</summary>
public static class SapRoleCompositionExpansion
{
    public static string Prepare(SapRoleAssignment[] current, SapRoleAssignment[] proposed, string[]? names,
        string[]? compositeNames, SapRoleComposition[]? composition, out SapRoleAssignment[] expanded, out string fingerprint)
    {
        expanded = Array.Empty<SapRoleAssignment>(); fingerprint = "";
        if (!SapRoleAssignmentValidation.IsValidSet(current) || !SapRoleAssignmentValidation.IsValidSet(proposed)
            || !SapRoleCatalogValidation.IsValidComposition(names, compositeNames, composition)) return "IncompleteCompositionRead";
        var composites = new HashSet<string>(compositeNames!, StringComparer.Ordinal);
        var involved = current.Concat(proposed).Any(row => composites.Contains(row.RoleName) || row.OriginFlag == "C");
        if (!involved) { expanded = proposed; return ""; }
        if (current.Concat(proposed).Any(row => !SapRoleCatalogValidation.IsValidName(row.RoleName)
            || row.OriginFlag != "" && row.OriginFlag != "C" || row.ValidFrom == "00000000" || row.ValidTo == "00000000"))
            return "UnresolvedAssignmentOrigin";
        var catalog = new HashSet<string>(names!, StringComparer.Ordinal);
        var relevant = new HashSet<string>(current.Concat(proposed).Where(row => composites.Contains(row.RoleName)).Select(row => row.RoleName), StringComparer.Ordinal);
        if (relevant.Any(parent => !catalog.Contains(parent)) || composition!.Any(edge => relevant.Contains(edge.CompositeRoleName)
            && (!catalog.Contains(edge.ChildRoleName) || composites.Contains(edge.ChildRoleName)))) return "InconsistentRoleComposition";
        var edges = composition!.ToLookup(edge => edge.CompositeRoleName, StringComparer.Ordinal);
        var error = Expand(current, composites, edges, out var observedExpansion);
        if (error != "") return error;
        if (!SapRoleAssignmentValidation.AreEquivalent(current, observedExpansion)) return "UnresolvedCompositeState";
        error = Expand(proposed, composites, edges, out var proposedExpansion);
        if (error != "") return error;
        // El escritor resuelve los cambios de origen con el RFC estándar de asignaciones,
        // porque ASSIGN por sí sola conserva el origen de una clave física ya existente.
        expanded = proposedExpansion;
        fingerprint = Fingerprint(names!, compositeNames!, composition!);
        return "";
    }

    public static bool HasMatchingOrigins(SapRoleAssignment[] current, SapRoleAssignmentOrigin[]? origins)
    {
        if (!SapRoleInventoryReadValidation.HasConsistentOrigins(current, origins)) return false;
        var lookup = origins!.ToDictionary(row => Key(row.RoleName, row.ValidFrom, row.ValidTo));
        return current.All(row =>
        {
            var origin = lookup[Key(row.RoleName, row.ValidFrom, row.ValidTo)];
            return origin.OrganizationFlag == "" && origin.ExcludedFlag == ""
                && (row.OriginFlag == "" && origin.CompositeFlag == "" || row.OriginFlag == "C" && origin.CompositeFlag == "X");
        });
    }

    private static string Expand(SapRoleAssignment[] roles, HashSet<string> composites,
        ILookup<string, SapRoleComposition> edges, out SapRoleAssignment[] result)
    {
        result = Array.Empty<SapRoleAssignment>();
        var direct = roles.Where(row => row.OriginFlag == "").ToArray();
        var rows = direct.ToDictionary(row => Key(row.RoleName, row.ValidFrom, row.ValidTo), Clone);
        foreach (var parent in direct.Where(row => composites.Contains(row.RoleName)))
        foreach (var edge in edges[parent.RoleName])
        {
            var key = Key(edge.ChildRoleName, parent.ValidFrom, parent.ValidTo);
            // La fila directa observada ocupa la misma clave física que ocuparía la heredada.
            // Conservar su origen; la relación con el padre se registra como información separada.
            if (rows.ContainsKey(key)) continue;
            if (rows.Count >= SapRoleAssignmentValidation.MaximumAssignments) return "TooManyAssignments";
            rows.Add(key, new SapRoleAssignment { RoleName = edge.ChildRoleName, ValidFrom = parent.ValidFrom, ValidTo = parent.ValidTo, OriginFlag = "C" });
        }
        result = rows.Values.OrderBy(row => row.RoleName, StringComparer.Ordinal).ThenBy(row => row.ValidFrom, StringComparer.Ordinal)
            .ThenBy(row => row.ValidTo, StringComparer.Ordinal).ToArray();
        return "";
    }

    private static Tuple<string, string, string> Key(string name, string from, string to) => Tuple.Create(name, from, to);
    private static SapRoleAssignment Clone(SapRoleAssignment row) => new SapRoleAssignment
        { RoleName = row.RoleName, ValidFrom = row.ValidFrom, ValidTo = row.ValidTo, OriginFlag = row.OriginFlag };

    internal static string Fingerprint(string[] names, string[] composites, SapRoleComposition[] composition)
    {
        var value = new StringBuilder();
        void Append(string part) => value.Append(part.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(part);
        Append("PFCG1"); Append(names.Length.ToString(CultureInfo.InvariantCulture));
        foreach (var name in names.OrderBy(name => name, StringComparer.Ordinal)) Append(name);
        Append(composites.Length.ToString(CultureInfo.InvariantCulture));
        foreach (var name in composites.OrderBy(name => name, StringComparer.Ordinal)) Append(name);
        Append(composition.Length.ToString(CultureInfo.InvariantCulture));
        foreach (var edge in composition.OrderBy(edge => edge.CompositeRoleName, StringComparer.Ordinal).ThenBy(edge => edge.ChildRoleName, StringComparer.Ordinal))
        { Append(edge.CompositeRoleName); Append(edge.ChildRoleName); }
        using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value.ToString()))).Replace("-", "");
    }
}
