using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class CertificationWorkbenchScopeProjector
{
    internal static ScopeResult Project(
        CertificationWorkbenchScopeProjectionSource source
    )
    {
        var peopleMap = source.Persons.ToDictionary(person => person.Id);
        var accounts = source.Accounts.Select(account =>
            new Dictionary<string, object?>
            {
                ["id"] = account.PublicId,
                ["username"] = account.Username,
                ["status"] = account.Status,
                ["accountType"] = account.AccountType,
                ["isPrivileged"] = account.IsPrivileged,
                ["person"] = account.PersonId.HasValue
                             && peopleMap.TryGetValue(account.PersonId.Value, out var person)
                    ? person.FirstName + " " + person.LastName
                    : "—"
            }).ToList();
        var persons = source.Persons.Select(person =>
            new Dictionary<string, object?>
            {
                ["id"] = person.PublicId,
                ["displayName"] = person.FirstName + " " + person.LastName,
                ["employeeNumber"] = person.EmployeeNumber,
                ["email"] = person.Email,
                ["status"] = person.EmploymentStatus
            }).ToList();
        var expectedRows = source.Roles
            .Select(role =>
                new Dictionary<string, object?>
                {
                    ["id"] = role.PublicId,
                    ["type"] = "Rol esperado",
                    ["code"] = role.Code,
                    ["name"] = role.Name,
                    ["criticality"] = role.Criticality
                })
            .Concat(source.Permissions.Select(permission =>
                new Dictionary<string, object?>
                {
                    ["id"] = permission.PublicId,
                    ["type"] = "Permiso esperado",
                    ["code"] = permission.Code,
                    ["name"] = permission.Name,
                    ["criticality"] = permission.Criticality
                }))
            .ToList();
        var warnings = BuildWarnings(
            source.IsPersonScope,
            source.SelectedPersonCount,
            accounts.Count,
            expectedRows.Count,
            source.Connectors.Count);
        var scopeName = BuildScopeName(
            source);

        return new ScopeResult(
            Name: scopeName,
            PersonIds: source.PersonIds.ToList(),
            AccountIds: source.Accounts.Select(account => account.Id).ToList(),
            ConnectorIds: source.Connectors.Select(connector => connector.Id).ToList(),
            Persons: persons,
            Accounts: accounts,
            ExpectedRows: expectedRows,
            Connectors: source.Connectors.Select(CertificationWorkbenchRowProjector.ProjectConnector).ToList(),
            BusinessApplications: source.BusinessApplications.Select(CertificationWorkbenchRowProjector.ProjectBusinessApplication).ToList(),
            Roles: source.Roles.Select(CertificationWorkbenchRowProjector.ProjectRole).ToList(),
            Permissions: source.Permissions.Select(CertificationWorkbenchRowProjector.ProjectPermission).ToList(),
            Warnings: warnings);
    }

    private static List<string> BuildWarnings(
        bool isPersonScope,
        int selectedPersonCount,
        int accountCount,
        int expectedRowCount,
        int connectorCount
    )
    {
        var warnings = new List<string>();

        if (isPersonScope && selectedPersonCount == 0)
        {
            warnings.Add("No se resolvió ninguna identidad válida para el alcance solicitado.");
        }
        if (accountCount == 0)
        {
            warnings.Add("No se encontraron cuentas para el alcance.");
        }
        if (expectedRowCount == 0)
        {
            warnings.Add("No hay modelo esperado para este alcance.");
        }
        if (connectorCount == 0)
        {
            warnings.Add("No hay conectores activos asociados a las plataformas del alcance.");
        }

        return warnings;
    }

    private static string BuildScopeName(
        CertificationWorkbenchScopeProjectionSource source
    )
    {
        return source.ScopeType switch
        {
            "OrganizationUnit" =>
                "Estructura organizativa · "
                + (source.OrganizationUnit?.Name ?? "sin seleccionar")
                + (source.IncludeOrganizationDescendants
                    ? " · incluye toda la rama"
                    : " · sólo nodo seleccionado"),
            "Branch" or "Department" or "Area" =>
                "Unidad organizativa · "
                + (source.OrganizationUnit?.Name ?? "sin seleccionar"),
            "Position" =>
                "Puesto · "
                + (source.Position?.Name ?? "sin seleccionar"),
            "Person" =>
                "Identidad · "
                + (source.Persons.Count == 1
                    ? source.Persons[0].FullName
                    : $"{source.Persons.Count} identidades seleccionadas"),
            "PersonApplication" =>
                "Identidad + aplicación · "
                + (source.Persons.Count == 1
                    ? source.Persons[0].FullName
                    : $"{source.Persons.Count} identidades")
                + (source.BusinessApplication is not null
                    ? $" · {source.BusinessApplication.Name}"
                    : string.Empty),
            "TechnicalPlatform" =>
                "Plataforma Técnica · "
                + (source.TechnicalPlatform?.Name ?? "sin seleccionar"),
            "PersonTechnicalPlatform" =>
                "Identidad + Plataforma Técnica · "
                + (source.Persons.Count == 1
                    ? source.Persons[0].FullName
                    : $"{source.Persons.Count} identidades")
                + (source.TechnicalPlatform is not null
                    ? $" · {source.TechnicalPlatform.Name}"
                    : string.Empty),
            "Tribe" =>
                "Tribe · "
                + (string.IsNullOrWhiteSpace(source.TribeCode)
                    ? "sin seleccionar"
                    : source.TribeCode),
            "Squad" =>
                "Squad · "
                + (string.IsNullOrWhiteSpace(source.SquadCode)
                    ? "sin seleccionar"
                    : source.SquadCode),
            "Chapter" =>
                "Chapter · "
                + (string.IsNullOrWhiteSpace(source.ChapterCode)
                    ? "sin seleccionar"
                    : source.ChapterCode),
            "Guild" =>
                "Guild · "
                + (string.IsNullOrWhiteSpace(source.GuildCode)
                    ? "sin seleccionar"
                    : source.GuildCode),
            "LaborRole" =>
                "Rol laboral · "
                + (source.LaborRole?.Name ?? "sin seleccionar"),
            _ => source.ScopeType
                 + (source.BusinessApplication is not null
                     ? $" · {source.BusinessApplication.Name}"
                     : source.TechnicalPlatform is not null
                         ? $" · {source.TechnicalPlatform.Name}"
                         : string.Empty)
        };
    }

}
