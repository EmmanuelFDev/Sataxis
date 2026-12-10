using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class CertificationWorkbenchResolvedScopeProjector
{
    internal static ScopeResult ProjectMultidimensional(
        CertificationResolvedScope resolved,
        CertificationWorkbenchScopeEntities entities
    )
    {
        var personRows = entities.Persons.Select(person =>
            new Dictionary<string, object?>
            {
                ["id"] = person.PublicId,
                ["displayName"] = person.FullName,
                ["employeeNumber"] = person.EmployeeNumber,
                ["email"] = person.Email,
                ["status"] = person.EmploymentStatus,
                ["organizationUnitId"] = (long?)null,
                ["positionId"] = (long?)null
            }).ToList();
        var warnings = new List<string>();

        if (entities.Persons.Count == 0)
        {
            warnings.Add("La intersección seleccionada no contiene identidades activas.");
        }
        if (entities.Accounts.Count == 0)
        {
            warnings.Add("Las identidades del alcance no tienen cuentas relacionadas en SATAxis.");
        }
        if (entities.Connectors.Count == 0)
        {
            warnings.Add("No hay conectores activos relacionados con las cuentas del alcance.");
        }

        return Project(
            resolved.Summary,
            entities,
            personRows,
            warnings,
            definition: null,
            missingExpectedWarning: "No existe acceso técnico observado para el alcance seleccionado.");
    }

    internal static ScopeResult ProjectDefinition(
        CertificationResolvedDefinitionScope resolved,
        CertificationWorkbenchScopeEntities entities
    )
    {
        var personRows = entities.Persons.Select(person =>
            new Dictionary<string, object?>
            {
                ["id"] = person.PublicId,
                ["name"] = person.FullName,
                ["employeeNumber"] = person.EmployeeNumber,
                ["email"] = person.Email,
                ["status"] = person.EmploymentStatus
            }).ToList();
        var warnings = new List<string>();

        if (entities.Persons.Count == 0)
        {
            warnings.Add("La selección organizativa no contiene identidades activas.");
        }
        if (resolved.TechnicalPlatformIds.Count == 0)
        {
            warnings.Add("La selección técnica no contiene plataformas.");
        }
        if (entities.Permissions.Count == 0 && !HasPhysicalRoles(entities))
        {
            warnings.Add("La selección técnica no contiene Roles físicos ni Permisos técnicos para evaluar.");
        }
        if (entities.Accounts.Count == 0)
        {
            warnings.Add("Las identidades seleccionadas no tienen cuentas activas en las plataformas técnicas del alcance.");
        }
        if (entities.Connectors.Count == 0)
        {
            warnings.Add("No hay conectores disponibles para obtener evidencia del alcance técnico.");
        }

        return Project(
            resolved.Summary,
            entities,
            personRows,
            warnings,
            resolved.Definition,
            missingExpectedWarning: null);
    }

    private static ScopeResult Project(
        string summary,
        CertificationWorkbenchScopeEntities entities,
        List<Dictionary<string, object?>> personRows,
        List<string> warnings,
        CertificationScopeDefinition? definition,
        string? missingExpectedWarning
    )
    {
        var peopleMap = entities.Persons.ToDictionary(person => person.Id);
        var accountRows = entities.Accounts.Select(account =>
            new Dictionary<string, object?>
            {
                ["id"] = account.PublicId,
                ["username"] = account.Username,
                ["status"] = account.Status,
                ["accountType"] = account.AccountType,
                ["isPrivileged"] = account.IsPrivileged,
                ["person"] = account.PersonId.HasValue
                             && peopleMap.TryGetValue(account.PersonId.Value, out var person)
                    ? person.FullName
                    : "—"
            }).ToList();
        var expected = entities.Roles.Select(role =>
            new Dictionary<string, object?>
            {
                ["id"] = role.PublicId,
                ["type"] = "Rol técnico",
                ["code"] = role.Code,
                ["name"] = role.Name,
                ["criticality"] = role.Criticality
            }).Concat(entities.Permissions.Select(permission =>
            new Dictionary<string, object?>
            {
                ["id"] = permission.PublicId,
                ["type"] = "Permiso técnico",
                ["code"] = permission.Code,
                ["name"] = permission.Name,
                ["criticality"] = permission.Criticality
            })).ToList();

        if (missingExpectedWarning is not null && expected.Count == 0)
        {
            warnings.Add(missingExpectedWarning);
        }

        return new ScopeResult(
            summary,
            entities.Persons.Select(person => person.Id).ToList(),
            entities.Accounts.Select(account => account.Id).ToList(),
            entities.Connectors.Select(connector => connector.Id).ToList(),
            personRows,
            accountRows,
            expected,
            entities.Connectors.Select(CertificationWorkbenchRowProjector.ProjectConnector).ToList(),
            entities.BusinessApplications.Select(CertificationWorkbenchRowProjector.ProjectBusinessApplication).ToList(),
            entities.Roles.Select(CertificationWorkbenchRowProjector.ProjectRole).ToList(),
            entities.Permissions.Select(CertificationWorkbenchRowProjector.ProjectPermission).ToList(),
            warnings,
            definition)
        {
            HasPhysicalRoles = HasPhysicalRoles(entities)
        };
    }

    private static bool HasPhysicalRoles(CertificationWorkbenchScopeEntities entities) =>
        entities.Roles.Any(role => TechnicalRoleMaterializationModes.Normalize(role.MaterializationMode)
            == TechnicalRoleMaterializationModes.PlatformEntitlement);
}
