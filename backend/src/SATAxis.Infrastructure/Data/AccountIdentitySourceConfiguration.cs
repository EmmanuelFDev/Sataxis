using System.Text.Json;
using Microsoft.Data.SqlClient;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Data;

/// <summary>Campos de destino e identificación realmente usados por cada tecnología y origen.</summary>
internal static class AccountIdentitySourceConfiguration
{
    private static readonly string[] Directory = ["server", "host", "ldapServer", "dc", "port", "ldapPort", "useSsl", "ssl", "ldaps", "domainDns", "domainNetbios", "domain", "defaultDomain"];
    private static readonly string[] Sql = ["server", "host", "sqlServer", "sqlServerName", "serverName", "dataSource", "sqlDatabase", "sqlDatabaseName", "databaseName", "database", "initialCatalog", "connectionString", "sqlConnectionString"];
    private static readonly string[] Sap = ["server", "host", "destination", "sapDestination", "client", "mandante", "systemNumber", "port"];
    private static readonly string[] SapRoles = Sap.Concat(["sapConnectionMode", "sapMessageServer", "sapMessageServerService", "sapSystemId", "sapLogonGroup"]).ToArray();
    private static readonly string[] Odbc = ["server", "host", "port", "library", "as400Library", "odbcConnectionString", "as400Dsn", "dsn", "connectionString"];
    private static readonly string[] Rest = ["endpoint", "host", "destination"];
    private static readonly string[] Source = ["baseDn", "searchBaseDn", "searchBase", "accountAttribute", "userNameAttribute", "accountSource", "accountTableSchema", "accountTable", "accountIdColumn", "accountNameColumn", "accountEnumerationQuery", "lookupByExternalIdCommandTemplate", "lookupByNameCommandTemplate"];

    internal static bool CouldAffectIdentity(string key) => Directory.Concat(Sql).Concat(SapRoles).Concat(Odbc).Concat(Rest).Concat(Source).Concat(OdbcConnectionConfiguration.DestinationFields)
        .Contains(key, StringComparer.OrdinalIgnoreCase);

    internal static Dictionary<string, string> Read(string json)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        return document.RootElement.EnumerateObject().ToDictionary(x => x.Name,
            x => x.Value.ValueKind switch { JsonValueKind.String => x.Value.GetString() ?? "", JsonValueKind.Null => "", _ => x.Value.GetRawText() }, StringComparer.OrdinalIgnoreCase);
    }

    internal static Dictionary<string, string> Merge(string connectionJson, string connectorJson,
        IReadOnlyDictionary<string, string> parameters, string type)
    {
        var config = Read(connectionJson);
        var operational = Read(connectorJson);
        foreach (var pair in operational)
            if (!OdbcConnectorTransport.IsConnectionProperty(type, pair.Key)) config[pair.Key] = pair.Value;
        foreach (var pair in parameters) config[pair.Key] = pair.Value;
        if (type == TechnicalConnectionTypes.ActiveDirectoryLdap)
        {
            // Un DN propio incluso vacío prevalece sobre parámetros y DN heredados.
            var ownKey = new[] { "baseDn", "searchBaseDn", "searchBase" }.FirstOrDefault(operational.ContainsKey);
            var dn = ownKey is not null ? operational[ownKey].Trim()
                : First(config, "", "baseDn", "searchBaseDn", "searchBase");
            config.Remove("searchBaseDn"); config.Remove("searchBase"); config["baseDn"] = dn;
        }
        return config;
    }

    internal static SortedDictionary<string, string> Project(IReadOnlyDictionary<string, string> config, string? type, bool includeSource)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        string[] physical = type switch
        {
            TechnicalConnectionTypes.ActiveDirectoryLdap => Directory,
            TechnicalConnectionTypes.SqlServer => Sql,
            TechnicalConnectionTypes.PowerShell or TechnicalConnectionTypes.CommandLine or TechnicalConnectionTypes.TestData => [],
            TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana => SapRoles,
            TechnicalConnectionTypes.SapHr or TechnicalConnectionTypes.SapSuccessFactors => Sap,
            TechnicalConnectionTypes.GenericOdbc when config.GetValueOrDefault(OdbcConnectionConfiguration.ModeKey) == OdbcConnectionConfiguration.FieldsMode
                => OdbcConnectionConfiguration.DestinationFields.ToArray(),
            TechnicalConnectionTypes.AS400Adapter or TechnicalConnectionTypes.BantotalAdapter or TechnicalConnectionTypes.GenericOdbc => Odbc,
            TechnicalConnectionTypes.GenericRestApi => Rest,
            TechnicalConnectionTypes.OracleDatabase or TechnicalConnectionTypes.PostgreSql or TechnicalConnectionTypes.MySql
                or TechnicalConnectionTypes.Db2 or TechnicalConnectionTypes.GenericDatabase => Sql.Concat(Odbc).ToArray(),
            TechnicalConnectionTypes.GenericFile => [],
            // Tipo desconocido: no asumir que un campo físico es irrelevante.
            _ => Directory.Concat(Sql).Concat(SapRoles).Concat(Odbc).Concat(Rest).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
        };
        if (type == TechnicalConnectionTypes.SqlServer) ProjectSqlDestination(config, result);
        else if (type == TechnicalConnectionTypes.ActiveDirectoryLdap)
        {
            // Ambos recorridos existentes deben conservar sus dependencias aunque
            // su precedencia de aliases no sea idéntica.
            result["discoveryserver"] = First(config, "", "server", "ldapServer", "host");
            result["operationserver"] = First(config, "", "ldapServer", "host", "server", "dc");
            var ssl = bool.TryParse(First(config, "false", "useSsl", "ssl", "ldaps"), out var enabled) && enabled;
            var port = First(config, "", "port", "ldapPort");
            result["discoveryport"] = int.TryParse(port, out var parsed) ? parsed.ToString() : ssl ? "636" : "389";
            result["operationport"] = int.TryParse(First(config, "", "port"), out var operationPort) ? operationPort.ToString() : "389";
            foreach (var key in new[] { "domainDns", "domainNetbios", "domain", "defaultDomain" })
                if (config.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)) result[key.ToLowerInvariant()] = value.Trim();
        }
        else foreach (var key in physical)
            if (config.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)) result[key.ToLowerInvariant()] = IdentityValue(key, value.Trim());
        if (!includeSource) return result;
        if (type == TechnicalConnectionTypes.ActiveDirectoryLdap)
        {
            result["basedn"] = First(config, "", "baseDn", "searchBaseDn", "searchBase");
            result["accountattribute"] = First(config, "sAMAccountName", "accountAttribute", "userNameAttribute");
        }
        else if (type == TechnicalConnectionTypes.SqlServer)
        {
            var source = config.GetValueOrDefault("accountSource")?.Trim() ?? "Native";
            result["accountsource"] = source;
            if (source == "SqlTable")
            {
                result["accounttableschema"] = config.GetValueOrDefault("accountTableSchema")?.Trim() ?? "dbo";
                result["accounttable"] = config.GetValueOrDefault("accountTable")?.Trim() ?? "";
                result["accountidcolumn"] = config.GetValueOrDefault("accountIdColumn")?.Trim() ?? "Id";
                result["accountnamecolumn"] = config.GetValueOrDefault("accountNameColumn")?.Trim() ?? "UserName";
            }
            else if (source == "Custom") AddCommands(config, result, enumeration: true);
        }
        else if (type == TechnicalConnectionTypes.GenericOdbc)
        {
            result["accountsource"] = config.GetValueOrDefault("accountSource")?.Trim() ?? "Custom";
            AddCommands(config, result, enumeration: true);
        }
        else if (type is TechnicalConnectionTypes.PowerShell or TechnicalConnectionTypes.CommandLine)
            AddCommands(config, result, enumeration: false);
        return result;
    }

    private static void AddCommands(IReadOnlyDictionary<string, string> config, SortedDictionary<string, string> result, bool enumeration)
    {
        foreach (var key in enumeration
            ? new[] { "lookupByExternalIdCommandTemplate", "lookupByNameCommandTemplate", "accountEnumerationQuery" }
            : new[] { "lookupByExternalIdCommandTemplate", "lookupByNameCommandTemplate" })
            result[key.ToLowerInvariant()] = config.GetValueOrDefault(key)?.Trim() ?? "";
    }

    private static string First(IReadOnlyDictionary<string, string> config, string fallback, params string[] keys)
        => keys.Select(key => config.GetValueOrDefault(key)).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim() ?? fallback;

    private static void ProjectSqlDestination(IReadOnlyDictionary<string, string> config, SortedDictionary<string, string> result)
    {
        var connectionString = First(config, "", "connectionString", "sqlConnectionString");
        SqlConnectionStringBuilder parsed;
        try { parsed = new(connectionString); }
        catch (ArgumentException)
        {
            // Configuración inválida: no asumir continuidad ni divulgar su contenido.
            result["invalidsqlconnection"] = Hash(connectionString); return;
        }
        var server = First(config, "", "sqlServer", "sqlServerName", "serverName", "server", "dataSource", "host");
        var database = First(config, "", "sqlDatabase", "sqlDatabaseName", "databaseName", "database", "initialCatalog");
        result["sqlserver"] = server.Length > 0 ? server : parsed.DataSource;
        result["sqldatabase"] = database.Length > 0 ? database : parsed.InitialCatalog;
        result["attachdbfilename"] = parsed.AttachDBFilename;
    }

    private static string IdentityValue(string key, string value)
    {
        if (key is not ("connectionString" or "sqlConnectionString" or "odbcConnectionString" or "as400Dsn" or "dsn")) return value;
        try
        {
            var parsed = new System.Data.Common.DbConnectionStringBuilder { ConnectionString = value };
            var destination = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in new[] { "driver", "dsn", "server", "data source", "database", "dbq", "host", "hostname", "port", "system", "library", "libraries", "current schema", "defaultlibraries", "protocol", "service name" })
                if (parsed.TryGetValue(name, out var field)) destination[name] = Convert.ToString(field) ?? "";
            // Tipo sin ejecutor propio: conservar una huella de destino reconocida,
            // sin considerar usuarios, contraseñas o parámetros de transporte.
            return JsonSerializer.Serialize(destination);
        }
        catch (ArgumentException)
        {
            return Hash(value);
        }
    }

    private static string Hash(string value) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
}
