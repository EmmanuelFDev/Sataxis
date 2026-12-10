using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace SATAxis.Sap.Contracts;

public static class SapRoleAssignmentValidation
{
    public const int MaximumAssignments = 10000;

    public static bool AreEquivalent(SapRoleAssignment[]? left, SapRoleAssignment[]? right)
    {
        if (!IsValidSet(left) || !IsValidSet(right) || left!.Length != right!.Length) return false;
        var keys = new HashSet<Tuple<string, string, string, string>>(left.Select(r => Tuple.Create(r.RoleName, r.ValidFrom, r.ValidTo, r.OriginFlag)));
        return right.All(r => keys.Contains(Tuple.Create(r.RoleName, r.ValidFrom, r.ValidTo, r.OriginFlag)));
    }

    public static bool IsValidSet(SapRoleAssignment[]? roles)
    {
        if (roles == null || roles.Length > MaximumAssignments) return false;
        var keys = new HashSet<Tuple<string, string, string, string>>();
        foreach (var role in roles)
        {
            if (!IsValid(role) || !keys.Add(Tuple.Create(role.RoleName, role.ValidFrom, role.ValidTo, role.OriginFlag))) return false;
        }
        return true;
    }

    public static string NormalizeDate(string value)
    {
        var normalized = value != null && value.Length == 10 && value[4] == '-' && value[7] == '-'
            ? value.Remove(7, 1).Remove(4, 1) : value;
        if (normalized == "00000000") return normalized;
        if (normalized == null || normalized.Length != 8 || normalized.Any(c => c < '0' || c > '9')
            || !DateTime.TryParseExact(normalized, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            throw new FormatException("La vigencia de la asignación SAP no contiene una fecha válida.");
        return normalized;
    }

    public static bool IsValid(SapRoleAssignment? role)
    {
        if (role == null || string.IsNullOrWhiteSpace(role.RoleName) || role.RoleName.Length > 30 || role.RoleName.Any(char.IsControl)
            || role.OriginFlag == null || role.OriginFlag.Length > 1 || role.OriginFlag.Any(char.IsControl)) return false;
        try
        {
            return NormalizeDate(role.ValidFrom) == role.ValidFrom && NormalizeDate(role.ValidTo) == role.ValidTo
                && (role.ValidFrom == "00000000" || role.ValidTo == "00000000" || string.CompareOrdinal(role.ValidFrom, role.ValidTo) <= 0);
        }
        catch (FormatException) { return false; }
    }
}
