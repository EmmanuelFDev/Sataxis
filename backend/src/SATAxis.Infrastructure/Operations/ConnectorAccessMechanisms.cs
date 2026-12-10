using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class ConnectorAccessMechanisms
{
    internal const string DuplicateMechanismTypeMessage = "Este Conector admite una sola configuración por tipo de mecanismo.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static bool Equivalent(IReadOnlyList<ConnectorAccessMechanismConfiguration> before,
        IReadOnlyList<ConnectorAccessMechanismConfiguration> after)
    {
        static JsonNode? Project(IReadOnlyList<ConnectorAccessMechanismConfiguration> mechanisms) =>
            JsonSerializer.SerializeToNode(mechanisms.OrderBy(mechanism => mechanism.Id).Select(mechanism =>
                mechanism with { Operations = mechanism.Operations.OrderBy(operation => operation.OperationType, StringComparer.Ordinal).ToArray() }), Json);

        return JsonNode.DeepEquals(Project(before), Project(after));
    }

    internal static IReadOnlyList<ConnectorAccessMechanismConfiguration> Read(Connector connector)
    {
        using var document = JsonDocument.Parse(connector.OperationalConfigurationJson);
        return document.RootElement.TryGetProperty("mechanisms", out var value)
            ? value.Deserialize<ConnectorAccessMechanismConfiguration[]>(Json) ?? [] : [];
    }

    internal static ConnectorAccessMechanismConfiguration? Resolve(Connector connector, Guid? id, string? expectedKind, bool requireEnabled = true)
    {
        if (!id.HasValue) return null;
        var mechanism = Read(connector).SingleOrDefault(value => value.Id == id.Value)
            ?? throw new InvalidOperationException("El mecanismo ya no pertenece al Conector del acceso.");
        if (requireEnabled && !mechanism.Enabled) throw new InvalidOperationException("El mecanismo está deshabilitado.");
        if (!string.IsNullOrEmpty(expectedKind) && mechanism.Kind != expectedKind)
            throw new InvalidOperationException("El mecanismo no coincide con el tipo de acceso configurado.");
        return mechanism;
    }

    internal static string? Validate(string connectionType, IReadOnlyList<ConnectorAccessMechanismConfiguration>? mechanisms,
        string? accountSource = null)
    {
        if (mechanisms is null || mechanisms.Any(value => value is null)) return "La lista de mecanismos no es válida.";
        if (mechanisms.Count > 50) return "Un Conector admite hasta 50 mecanismos.";
        if (mechanisms.Any(value => string.IsNullOrWhiteSpace(value.Name)))
            return "Complete el nombre de cada configuración de mecanismo.";
        if (mechanisms.GroupBy(value => value.Name.Trim(), StringComparer.OrdinalIgnoreCase).Any(group => group.Count() > 1))
            return "Cada configuración debe tener un nombre único dentro del Conector.";
        if (mechanisms.Any(value => value.Id == Guid.Empty) || mechanisms.GroupBy(value => value.Id).Any(group => group.Count() != 1))
            return "Cada mecanismo requiere un identificador único.";
        if (connectionType is (TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.GenericOdbc)
            && mechanisms.GroupBy(value => value.Kind, StringComparer.Ordinal).Any(group => group.Count() > 1))
            return DuplicateMechanismTypeMessage;
        var supported = ConnectorOperationConfigurationService.SupportedActions(connectionType);
        foreach (var mechanism in mechanisms)
        {
            var errors = new List<ValidationResult>();
            if (!Validator.TryValidateObject(mechanism, new ValidationContext(mechanism), errors, true)) return errors[0].ErrorMessage;
            if (!supported.Contains(mechanism.Kind)) return "El mecanismo no es compatible con el tipo de Conexión.";
            if (mechanism.Kind == "SqlEntitlementTable" && new[] { mechanism.Schema, mechanism.Table, mechanism.AccountColumn, mechanism.AccessColumn }.Any(string.IsNullOrWhiteSpace))
                return "El mecanismo de tabla requiere esquema, tabla, columna de cuenta y columna de acceso.";
            if (!string.IsNullOrWhiteSpace(mechanism.MinimumAccessReference)
                && (connectionType != TechnicalConnectionTypes.SqlServer || mechanism.Kind != "SqlEntitlementTable"
                    || !string.IsNullOrWhiteSpace(mechanism.StatusColumn)))
                return "El perfil mínimo sólo se admite en una tabla SQL de perfil único sin columna de estado.";
            if (connectionType is TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.GenericOdbc)
            {
                var hasCustomInventory = !string.IsNullOrWhiteSpace(mechanism.AccessQuery);
                if (mechanism.Enabled && !hasCustomInventory
                    && (mechanism.Kind == "SqlCustomCommand" || accountSource == "Custom" && mechanism.Kind == "SqlEntitlementTable"))
                    return $"El mecanismo «{mechanism.Name}» requiere consultas de inventario completo y acotado.";
                if (hasCustomInventory)
                {
                    if (Services.SqlReadOnlyStatementValidator.Validate(mechanism.AccessQuery) is { } inventoryError)
                        return inventoryError;
                    if (Services.SqlReadOnlyStatementValidator.ValidateExhaustiveInventory(mechanism.AccessQuery) is { } coverageError)
                        return coverageError;
                    if (string.IsNullOrWhiteSpace(mechanism.ScopedAccessQuery)
                        || !mechanism.ScopedAccessQuery.Contains("{{SATAxisExternalAccountIdParameters}}", StringComparison.Ordinal))
                        return $"El mecanismo «{mechanism.Name}» requiere una consulta acotada por ID externo con {{{{SATAxisExternalAccountIdParameters}}}}.";
                    var scopedQuery = mechanism.ScopedAccessQuery.Replace("{{SATAxisExternalAccountIdParameters}}", "@SataxisExternalAccountId0", StringComparison.Ordinal);
                    if (Services.SqlReadOnlyStatementValidator.Validate(scopedQuery) is { } scopedError)
                        return scopedError;
                    if (Services.SqlReadOnlyStatementValidator.ValidateExhaustiveInventory(scopedQuery) is { } scopedCoverageError)
                        return scopedCoverageError;
                }
                else if (!string.IsNullOrWhiteSpace(mechanism.ScopedAccessQuery))
                    return $"El mecanismo «{mechanism.Name}» tiene una consulta acotada sin inventario completo.";
            }
            if (mechanism.Operations is null || mechanism.Operations.Any(value => value is null)) return "La lista de operaciones no es válida.";
            if (mechanism.Enabled && (mechanism.Kind == "SqlCustomCommand" || mechanism.Kind == "PlatformPermission"
                    && connectionType is (TechnicalConnectionTypes.PowerShell or TechnicalConnectionTypes.CommandLine)) && mechanism.Operations.Count == 0)
                return "El mecanismo personalizado requiere configurar las operaciones comunes de Roles y Permisos.";
            if (!string.IsNullOrEmpty(mechanism.StatusColumn) && (string.IsNullOrWhiteSpace(mechanism.ActiveValue) || string.IsNullOrWhiteSpace(mechanism.RevokedValue) || mechanism.ActiveValue == mechanism.RevokedValue))
                return "Los valores de estado activo y revocado deben ser distintos y no estar vacíos.";
            if (mechanism.Operations.Count > 5 || mechanism.Operations.GroupBy(value => value.OperationType).Any(group => group.Count() > 1))
                return "Cada operación debe aparecer una sola vez en el mecanismo.";
            foreach (var operation in mechanism.Operations)
            {
                if (!Validator.TryValidateObject(operation, new ValidationContext(operation), errors, true)) return errors[0].ErrorMessage;
                if (mechanism.Kind == "SqlEntitlementTable" && !string.IsNullOrWhiteSpace(mechanism.ApplicationColumn)
                    && !string.IsNullOrWhiteSpace(operation.CommandTemplate)
                    && Services.SqlAccessScopeCommandValidator.Validate(operation.CommandTemplate, "@ExternalApplicationIdentifier") is { } applicationError)
                    return applicationError;
                if (operation.MaxRetries > 0 && operation.IdempotencyMode != "Executor")
                    return "Los reintentos requieren una operación idempotente.";
                if ((operation.CommandTemplate is not null || mechanism.Kind is "SqlCustomCommand" or "PlatformPermission"
                    || mechanism.Kind == "SqlEntitlementTable" && operation.OperationType == "Rollback")
                    && operation.ExecutionMode == "Automatic" && string.IsNullOrWhiteSpace(operation.CommandTemplate))
                    return "Cada operación personalizada automática requiere su comando.";
                if (operation.ExecutionMode == "Automatic" && operation.OperationType is ("Grant" or "Revoke" or "Rollback")
                    && !string.IsNullOrWhiteSpace(operation.CommandTemplate))
                {
                    foreach (var dependency in new[] { "Query", "Verify" })
                    {
                        var configured = mechanism.Operations.SingleOrDefault(row => row.OperationType == dependency);
                        if (configured?.ExecutionMode == "Unavailable" || mechanism.Kind is ("SqlCustomCommand" or "PlatformPermission")
                            && (configured is null || string.IsNullOrWhiteSpace(configured.CommandTemplate)))
                            return "Los comandos que modifican accesos requieren Consultar estado previo y Verificar resultado disponibles para el mismo tipo de acceso.";
                    }
                }
                if (connectionType == TechnicalConnectionTypes.CommandLine && !string.IsNullOrWhiteSpace(operation.CommandTemplate))
                {
                    try { ConnectorOperationConfigurationService.NormalizeCommandTemplate(connectionType, operation.CommandTemplate); }
                    catch (InvalidOperationException error) { return error.Message; }
                }
                if (connectionType == TechnicalConnectionTypes.ActiveDirectoryLdap && !string.IsNullOrEmpty(operation.CommandTemplate))
                    return "Active Directory utiliza el ejecutor nativo y no admite comandos libres.";
                if (connectionType is (TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.GenericOdbc) && !string.IsNullOrWhiteSpace(operation.CommandTemplate))
                {
                    if (operation.CommandTemplate.Contains("{{", StringComparison.Ordinal)) return "SQL requiere parámetros tipados.";
                    if (operation.OperationType is "Query" or "Verify"
                        && Services.SqlReadOnlyStatementValidator.Validate(operation.CommandTemplate) is { } error) return error;
                }
            }
        }
        return null;
    }
}
