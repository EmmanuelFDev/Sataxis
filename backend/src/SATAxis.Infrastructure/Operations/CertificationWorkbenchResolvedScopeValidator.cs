using SATAxis.Application.Certification;

namespace SATAxis.Infrastructure.Operations;

internal static class CertificationWorkbenchResolvedScopeValidator
{
    internal static string? Validate(
        ScopeResult scope
    )
    {
        if (scope.Definition is null)
        {
            return ValidateLegacy(
                "Person",
                scope
            );
        }

        if (scope.PersonIds.Count == 0)
        {
            return "La selección organizativa no contiene Identidades activas para certificar.";
        }

        if (scope.Permissions.Count == 0 && !scope.HasPhysicalRoles)
        {
            return "La selección técnica no contiene Roles físicos ni Permisos técnicos para certificar.";
        }

        return null;
    }

    private static string? ValidateLegacy(
        string scopeType,
        ScopeResult scope
    )
    {
        if (CertificationScopeTypeClassifier.IsTechnical(scopeType))
        {
            return null;
        }

        if (scope.Persons.Count == 0)
        {
            return "El alcance organizativo no resolvió identidades activas. Revise la selección antes de generar la campaña.";
        }

        if (scope.Accounts.Count == 0)
        {
            return "Las identidades alcanzadas no poseen cuentas activas dentro de la selección técnica. Revise cuentas, aplicaciones y conectores antes de ejecutar.";
        }

        return null;
    }
}
