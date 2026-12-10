using System;
using System.Collections.Generic;
using System.Linq;

namespace SATAxis.Sap.Contracts;

/// <summary>Lectura para inventario; nunca sustituye la precondición estricta de identidad o escritura.</summary>
public static class SapRoleInventoryReadValidation
{
    // Comprobados en T100 de IDES: dirección no leída y empresa no determinada.
    // No habilitar otras advertencias por similitud de texto o por ser de tipo W.
    public static bool IsAcceptedReturn(SapReturnMessage? value) => value != null
        && (value.Type == "S" || value.Type == "I" || value.Type == ""
            || value.Type == "W" && value.Id == "01" && (value.Number == "069" || value.Number == "076"));

    public static bool IsCompleteRead(SapBridgeResponse read, string accountName) => read.Success
        && read.ConnectionVerified && read.NcoLoaded && read.Operation == SapBridgeProtocol.ReadUserRoleInventory
        && read.AccountName == accountName && SapAccountInventoryValidation.IsValidName(accountName)
        && string.IsNullOrEmpty(read.ErrorCode) && !read.MutationPossible
        && read.Returns != null && read.Returns.All(IsAcceptedReturn)
        && read.Accounts != null && read.Accounts.Length == 0 && SapRoleAssignmentValidation.IsValidSet(read.Roles)
        && read.AssignmentOriginsComplete && HasConsistentOrigins(read.Roles, read.AssignmentOrigins);

    public static bool HasConsistentOrigins(SapRoleAssignment[]? roles, SapRoleAssignmentOrigin[]? origins)
    {
        if (!SapRoleAssignmentValidation.IsValidSet(roles) || origins == null
            || origins.Length > SapRoleAssignmentValidation.MaximumAssignments) return false;
        var observed = new HashSet<Tuple<string, string, string>>(roles!.Select(r => Tuple.Create(r.RoleName, r.ValidFrom, r.ValidTo)));
        var source = new HashSet<Tuple<string, string, string>>();
        foreach (var origin in origins)
        {
            if (origin == null || !SapRoleCatalogValidation.IsValidName(origin.RoleName)
                || !ValidFlag(origin.OrganizationFlag) || !ValidFlag(origin.CompositeFlag) || !ValidFlag(origin.ExcludedFlag)
                || !SapRoleAssignmentValidation.IsValid(new SapRoleAssignment { RoleName = origin.RoleName,
                    ValidFrom = origin.ValidFrom, ValidTo = origin.ValidTo })
                || !source.Add(Tuple.Create(origin.RoleName, origin.ValidFrom, origin.ValidTo))) return false;
        }
        // Dos lecturas diferentes no forman una fotografía atómica. La discrepancia impide publicar o retirar evidencia.
        return source.SetEquals(observed);
    }

    private static bool ValidFlag(string? value) => value != null && value.Length <= 1 && !value.Any(char.IsControl);
}
