using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class TechnicalAccessReviewLabels
{
    internal static string? Translate(string property, string value) => property.ToLowerInvariant() switch
    {
        "action" => Mechanism(value),
        "externalreferencetype" => value == "SamAccountName" ? "Nombre de cuenta de Active Directory (sAMAccountName)" : Mechanism(value),
        "resourcetype" => value switch
        {
            "Function" => "Función",
            "Screen" => "Pantalla",
            "Transaction" => "Transacción",
            "Menu" => "Menú",
            "Folder" => "Carpeta",
            "License" => "Licencia",
            "Object" => "Objeto",
            "PlatformRole" => "Rol de plataforma",
            "ActiveDirectoryGroup" => "Grupo de Active Directory",
            _ => null
        },
        "executionmode" => value switch
        {
            TechnicalPermissionExecutionModes.InheritConnector => "Heredar del Conector",
            TechnicalPermissionExecutionModes.Automatic => "Automático",
            TechnicalPermissionExecutionModes.Unavailable => "No disponible",
            "Manual" => "Manual",
            "Native" => "Nativo",
            _ => null
        },
        "materializationmode" => value switch
        {
            TechnicalRoleMaterializationModes.LogicalContainer => "Sólo contenedor lógico",
            TechnicalRoleMaterializationModes.PlatformEntitlement => "Acceso físico de la plataforma",
            _ => null
        },
        "defaulttargetscope" or "targetscope" => value switch
        {
            TechnicalRoleOperationTargetScopes.RoleOnly => "Sólo el Rol Técnico",
            TechnicalRoleOperationTargetScopes.ContentsOnly => "Sólo su contenido",
            TechnicalRoleOperationTargetScopes.RoleAndContents => "El Rol Técnico y su contenido",
            _ => null
        },
        "configurationsource" => value switch
        {
            TechnicalRoleOperationConfigurationSources.Inherited => "Heredar del Conector",
            TechnicalRoleOperationConfigurationSources.Override => "Personalizar",
            TechnicalRoleOperationConfigurationSources.Disabled => "No disponible",
            _ => null
        },
        "idempotencymode" => value switch
        {
            "None" => "Sin garantía",
            "Executor" => "Garantizada por el ejecutor",
            _ => null
        },
        _ => null
    };

    private static string? Mechanism(string value) => value switch
    {
        "AdGroupMembership" => "Grupo de Active Directory",
        "SqlDatabaseRole" => "Rol de base de datos",
        "SqlObjectGrant" => "Permiso sobre tabla completa",
        "SqlEntitlementTable" => "Tabla de accesos de una aplicación",
        "SqlCustomCommand" => "SQL personalizado",
        "PlatformPermission" => "Comandos personalizados",
        "SapRoleProfile" => "Rol SAP simple o compuesto (RFC)",
        "IbmIGroupMembership" => "Grupo o grupo suplementario",
        "IbmIObjectAuthority" => "Autoridad sobre objeto",
        "IbmIAuthorizationList" => "Lista de autorización",
        _ => null
    };
}
