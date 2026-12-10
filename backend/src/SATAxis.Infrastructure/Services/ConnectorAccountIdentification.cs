using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

/// <summary>Definición de identificación del Conector. El ámbito se deriva del destino y del origen.</summary>
internal sealed record ConnectorAccountIdentification(
    long BusinessApplicationId,
    string AccountResolutionExecutorType,
    string LookupByExternalIdCommandTemplate,
    string LookupByNameCommandTemplate,
    string ExternalAccountIdType,
    string ExternalAccountScope)
{
    public string AccountSource { get; init; } = "Native";

    public static bool CanResolve(Connector connector)
    {
        var type = connector.TechnicalConnection.Type;
        if (type is TechnicalConnectionTypes.ActiveDirectoryLdap or TechnicalConnectionTypes.SqlServer
            or TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana) return true;
        if (type is not (TechnicalConnectionTypes.PowerShell or TechnicalConnectionTypes.CommandLine or TechnicalConnectionTypes.GenericOdbc)) return false;
        var definition = From(connector, 0);
        return !string.IsNullOrWhiteSpace(definition.LookupByExternalIdCommandTemplate)
            && !string.IsNullOrWhiteSpace(definition.LookupByNameCommandTemplate);
    }

    public static ConnectorAccountIdentification From(Connector connector, long applicationId)
    {
        using var document = JsonDocument.Parse(connector.OperationalConfigurationJson);
        var configuration = document.RootElement;
        string Read(string key, string fallback = "") => configuration.TryGetProperty(key, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() ?? fallback : fallback;

        var source = Read("accountSource", "Native");
        var byId = Read("lookupByExternalIdCommandTemplate");
        var byName = Read("lookupByNameCommandTemplate");
        var type = connector.TechnicalConnection.Type;
        var idType = "ExternalId";
        var scopeSource = source;

        if (type == TechnicalConnectionTypes.ActiveDirectoryLdap)
        {
            source = "Native";
            scopeSource = source;
            idType = "SID";
            byId = byName = string.Empty;
        }
        else if (type is TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana)
        {
            source = scopeSource = "SapAbapUser";
            idType = "SapClientUserName";
            byId = byName = string.Empty;
        }
        else if (type == TechnicalConnectionTypes.SqlServer && source == "Native")
        {
            idType = "SqlDatabasePrincipal";
            const string identifier = "CONCAT(principal_id, N':', CONVERT(varchar(256), sid, 1), N':', CONVERT(varchar(33), create_date, 126))";
            var projection = $"SELECT TOP (2) {identifier} AS ExternalAccountId, name AS ResolvedAccountName, N'Active' AS ExternalAccountStatus FROM sys.database_principals WHERE principal_id > 4 AND type IN ('S','U','G','E','X') AND ";
            byId = projection + identifier + " = @ExternalAccountId;";
            byName = projection + "name = @UserName;";
        }
        else if (type == TechnicalConnectionTypes.SqlServer && source == "SqlTable")
        {
            var schema = QuoteIdentifier(Read("accountTableSchema", "dbo"));
            var table = QuoteIdentifier(Read("accountTable"));
            var id = QuoteIdentifier(Read("accountIdColumn", "Id"));
            var name = QuoteIdentifier(Read("accountNameColumn", "UserName"));
            idType = "SqlTableKey";
            var projection = $"SELECT TOP (2) CONVERT(nvarchar(max), {id}) AS ExternalAccountId, CONVERT(nvarchar(max), {name}) AS ResolvedAccountName, N'Active' AS ExternalAccountStatus FROM {schema}.{table} WHERE ";
            byId = projection + $"CONVERT(nvarchar(max), {id}) = @ExternalAccountId;";
            byName = projection + $"{name} = @UserName;";
        }
        else
        {
            if (type != TechnicalConnectionTypes.SqlServer)
                scopeSource = $"{source}|{byId}|{byName}";
        }

        // El ámbito nunca depende del nombre de la Aplicación ni de texto libre del usuario.
        var scope = string.Empty;
        if (type != TechnicalConnectionTypes.SqlServer || source is "Native" or "SqlTable")
        {
            var sourceHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                $"{connector.TechnicalConnection.AccountSourceRevision:N}|{connector.AccountSourceRevision:N}|{scopeSource}")))[..24];
            scope = $"{connector.TechnicalConnection.PublicId:N}:{sourceHash}";
        }
        return new(applicationId, "Connector", byId, byName, idType, scope) { AccountSource = source };
    }

    private static string QuoteIdentifier(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 128 || value.Any(char.IsControl))
            throw new InvalidOperationException("El identificador SQL debe contener entre 1 y 128 caracteres válidos.");
        return "[" + value.Replace("]", "]]", StringComparison.Ordinal) + "]";
    }
}
