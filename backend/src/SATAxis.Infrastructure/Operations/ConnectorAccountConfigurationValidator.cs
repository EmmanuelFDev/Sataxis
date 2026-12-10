using System.ComponentModel.DataAnnotations;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

internal static class ConnectorAccountConfigurationValidator
{
    public static string? Validate(string connectionType, PutConnectorConfigurationRequest configuration)
    {
        var errors = new List<ValidationResult>();
        if (!Validator.TryValidateObject(configuration, new ValidationContext(configuration), errors, true))
            return errors[0].ErrorMessage;
        if (configuration.AccountNamePolicyMode == "Custom" && string.IsNullOrWhiteSpace(configuration.AccountNamePolicyExpression))
            return "La política personalizada requiere una expresión de nombres.";
        if (connectionType == TechnicalConnectionTypes.ActiveDirectoryLdap && configuration.AccountSource != "Native")
            return "Active Directory utiliza la identificación nativa por SID.";
        if (connectionType == TechnicalConnectionTypes.GenericOdbc && configuration.AccountSource != "Custom")
            return "ODBC requiere consultas personalizadas de Cuentas.";
        if (connectionType != TechnicalConnectionTypes.SqlServer && configuration.AccountSource == "SqlTable")
            return "La identificación mediante una tabla requiere una Conexión SQL Server.";
        if (configuration.AccountSource == "SqlTable"
            && new[] { configuration.AccountTableSchema, configuration.AccountTable, configuration.AccountIdColumn, configuration.AccountNameColumn }
                .Any(value => string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl)))
            return "Complete el esquema, la tabla y las columnas de identificación de cuentas.";
        if (connectionType is TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.GenericOdbc)
        {
            if (!string.IsNullOrWhiteSpace(configuration.AccountEnumerationQuery))
            {
                if (SqlReadOnlyStatementValidator.Validate(configuration.AccountEnumerationQuery) is { } enumerationError)
                    return "La enumeración de Cuentas requiere una consulta de sólo lectura: " + enumerationError;
                if (configuration.AccountEnumerationQuery.Contains("{{", StringComparison.Ordinal))
                    return "La enumeración de Cuentas no admite filtros por Identidad ni interpolación de la política.";
            }
            if (configuration.AccountSource == "Custom" && configuration.AccountNamePolicyMode == "Custom"
                && string.IsNullOrWhiteSpace(configuration.AccountEnumerationQuery))
                return "La política personalizada requiere una consulta de enumeración completa con ExternalAccountId y AccountName.";
            if (!string.IsNullOrWhiteSpace(configuration.AccessQuery) || !string.IsNullOrWhiteSpace(configuration.ScopedAccessQuery))
                return "Las consultas de inventario SQL deben definirse dentro de cada mecanismo de acceso.";
            if (configuration.AccountSource == "Custom" && configuration.Mechanisms?.Any(x => x is not null && x.Enabled) != true)
                return "El origen de cuentas por consultas personalizadas requiere un mecanismo de acceso habilitado con inventario.";
            if (configuration.AccountSource != "Native" && configuration.Mechanisms?.Any(x => x is not null && x.Kind is "SqlDatabaseRole" or "SqlObjectGrant") == true)
                return "Los roles de base y permisos nativos requieren usuarios nativos de SQL Server.";
            if (configuration.AccountSource == "SqlTable"
                && configuration.Mechanisms?.Any(x => x is not null && x.Enabled && x.Kind == "SqlEntitlementTable") != true)
                return "El inventario estándar de cuentas en tabla requiere una configuración habilitada de Tabla de accesos o una consulta de inventario personalizada.";
        }
        if (connectionType is TechnicalConnectionTypes.PowerShell or TechnicalConnectionTypes.CommandLine
            && configuration.AccountSource != "Custom")
            return "Este Conector requiere sus comandos de identificación de cuentas.";
        if (configuration.AccountSource == "Custom")
        {
            if (string.IsNullOrWhiteSpace(configuration.LookupByExternalIdCommandTemplate)
                || string.IsNullOrWhiteSpace(configuration.LookupByNameCommandTemplate))
                return "Complete las consultas de identificación por nombre y por identificador externo.";
            if (connectionType is TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.GenericOdbc)
            {
                foreach (var query in new[] { configuration.LookupByExternalIdCommandTemplate, configuration.LookupByNameCommandTemplate })
                {
                    var error = SqlReadOnlyStatementValidator.Validate(query);
                    if (error is not null) return "La identificación SQL requiere consultas de sólo lectura: " + error;
                    if (query.Contains("{{", StringComparison.Ordinal))
                        return "La identificación SQL requiere parámetros tipados; no admite interpolación de texto.";
                }
            }
            if (connectionType == TechnicalConnectionTypes.CommandLine)
            {
                try
                {
                    ConnectorOperationConfigurationService.NormalizeCommandTemplate(connectionType, configuration.LookupByExternalIdCommandTemplate);
                    ConnectorOperationConfigurationService.NormalizeCommandTemplate(connectionType, configuration.LookupByNameCommandTemplate);
                }
                catch (InvalidOperationException error) { return error.Message; }
            }
        }
        return ConnectorAccessMechanisms.Validate(connectionType, configuration.Mechanisms, configuration.AccountSource);
    }

}
