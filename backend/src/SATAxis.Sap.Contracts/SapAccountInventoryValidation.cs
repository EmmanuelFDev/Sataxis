using System;
using System.Linq;

namespace SATAxis.Sap.Contracts;

/// <summary>Límite de lectura completa; alcanzar una fila adicional invalida todo el inventario.</summary>
public static class SapAccountInventoryValidation
{
    public const int MaximumAccounts = 50_000;

    public static bool IsValidName(string? name) => !string.IsNullOrWhiteSpace(name)
        && name!.Length <= 12 && name == name.Trim() && name == name.ToUpperInvariant()
        && !name.Any(char.IsControl);

    public static bool IsValid(string[]? names) => names != null && names.Length <= MaximumAccounts
        && names.All(IsValidName)
        && names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Length;
}
