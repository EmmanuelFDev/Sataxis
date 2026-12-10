using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace SATAxis.Application.Operations;

/// <summary>Esquema de los campos de conexión que administra el editor, por tecnología.</summary>
public static class TechnicalConnectionUpdateConfiguration
{
    private static readonly string[] Common = ["host", "credentialSource", "username", "bindUser", "user", "pamEndpoint"];
    private static readonly Dictionary<string, string[]> Fields = new(StringComparer.Ordinal)
    {
        ["ActiveDirectoryLdap"] = ["ldapServer", "port", "domainDns", "domainNetbios", "domain", "useSsl", "ldapAuthentication", "authenticationType", "authType", "timeoutSeconds"],
        ["SqlServer"] = ["sqlServer", "sqlServerName", "serverName", "sqlDatabase", "sqlDatabaseName", "databaseName", "sqlIntegratedSecurity", "integratedSecurity", "sqlEncrypt", "sqlTrustServerCertificate", "trustServerCertificate"],
        ["SapRoles"] = ["destination", "sapDestination", "client", "mandante", "systemNumber", "language", "sapLanguage", "sapConnectionMode", "sapMessageServer", "sapMessageServerService", "sapSystemId", "sapLogonGroup"],
        ["AS400Adapter"] = ["port", "library", "as400Library"],
        ["GenericRestApi"] = ["endpoint", "restAuthentication", "apiKeyHeader", "requestTimeoutSeconds", "timeoutSeconds"],
        ["TestData"] = [], ["PowerShell"] = [], ["CommandLine"] = [], ["OracleDatabase"] = [],
        ["PostgreSql"] = [], ["MySql"] = [], ["Db2"] = [], ["SapHr"] = [], ["SapSuccessFactors"] = [],
        ["SapHana"] = ["destination", "sapDestination", "client", "mandante", "systemNumber", "language", "sapLanguage", "sapConnectionMode", "sapMessageServer", "sapMessageServerService", "sapSystemId", "sapLogonGroup"], ["BantotalAdapter"] = [], ["GenericDatabase"] = [],
        ["GenericOdbc"] = [..OdbcConnectionConfiguration.DestinationFields, OdbcConnectionConfiguration.AuthenticationKey],
        ["GenericFile"] = []
    };
    private static readonly HashSet<string> Booleans = new(["useSsl", "sqlIntegratedSecurity", "integratedSecurity", "sqlEncrypt", "sqlTrustServerCertificate", "trustServerCertificate"]);
    private static readonly HashSet<string> Credentials = new(["password", "bindPassword", "credentialPassword", "clientSecret", "secret", "token", "accessToken", "refreshToken", "apiKey", "authorization", "connectionString", "sqlConnectionString", "odbcConnectionString", "as400Dsn", "dsn", "pwd", "passwd", "privateKey", "accessKey"], StringComparer.Ordinal);

    public static bool IsCredential(string key) => Credentials.Contains(key);
    public static bool IsEditable(string type, string key) => Fields.TryGetValue(type, out var fields) && (Common.Contains(key) || fields.Contains(key));

    // null retira explícitamente una opción conocida; nunca habilita claves internas ni secretos.
    public static JsonElement Normalize(JsonElement configuration, string previousType, string type)
    {
        foreach (var field in configuration.EnumerateObject().Where(pair => pair.Value.ValueKind == JsonValueKind.Null))
            if (!IsEditable(previousType, field.Name) && !IsEditable(type, field.Name))
                throw new ValidationException("La configuración contiene una opción que no pertenece al tipo de conexión anterior ni al propuesto.");
        return JsonSerializer.SerializeToElement(configuration.EnumerateObject().Where(pair => pair.Value.ValueKind != JsonValueKind.Null)
            .ToDictionary(pair => pair.Name, pair => pair.Value.Clone()));
    }

    public static JsonElement Project(string type, string json)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        return JsonSerializer.SerializeToElement(document.RootElement.EnumerateObject()
            .Where(pair => IsEditable(type, pair.Name)).ToDictionary(pair => pair.Name, pair => pair.Value.Clone()));
    }

    public static IEnumerable<ValidationResult> Validate(string type, JsonElement configuration)
    {
        if (!Fields.ContainsKey(type)) { yield return new("El tipo de Conexión Técnica no está admitido."); yield break; }
        if (configuration.ValueKind != JsonValueKind.Object) { yield return new("La configuración debe ser un objeto JSON."); yield break; }
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in configuration.EnumerateObject())
        {
            if (field.Value.ValueKind == JsonValueKind.Null && keys.Add(field.Name)
                && (Common.Contains(field.Name) || Fields.Values.Any(fields => fields.Contains(field.Name)))) continue;
            if (!keys.Add(field.Name) || !IsEditable(type, field.Name))
            { yield return new("La configuración contiene un campo no admitido para el tipo de conexión."); continue; }
            if (Booleans.Contains(field.Name))
            {
                if (field.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) yield return new("La configuración contiene un indicador inválido.");
            }
            else if (field.Name is "port" or "requestTimeoutSeconds" or "timeoutSeconds")
            {
                if (field.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number)
                    || !int.TryParse(field.Value.ToString(), out var number) || number < 1 || number > (field.Name == "port" ? 65535 : 3600))
                    yield return new("El puerto o tiempo de espera no es válido.");
                else if (type == "ActiveDirectoryLdap" && field.Name == "timeoutSeconds" && number is < 5 or > 60)
                    yield return new("El tiempo máximo LDAP debe estar entre 5 y 60 segundos.");
            }
            else if (field.Value.ValueKind != JsonValueKind.String || field.Value.GetString()!.Length > 4000)
                yield return new("La configuración contiene un valor inválido.");
        }
        string Text(string name) => configuration.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
        string First(params string[] names) => names.Select(Text).FirstOrDefault(value => value.Length > 0) ?? "";
        var authentication = First("ldapAuthentication", "authenticationType", "authType");
        if (new[] { "ldapAuthentication", "authenticationType", "authType" }.Select(Text).Where(value => value.Length > 0).Distinct().Count() > 1)
            yield return new("Las opciones de autenticación LDAP son contradictorias.");
        if (authentication.Length > 0 && !new[] { "Negotiate", "Kerberos", "Ntlm", "Basic", "Anonymous" }.Contains(authentication))
            yield return new("La autenticación LDAP no es válida.");
        if (authentication == "Basic" && (!configuration.TryGetProperty("useSsl", out var ssl) || ssl.ValueKind != JsonValueKind.True))
            yield return new("La autenticación LDAP Basic requiere LDAPS/SSL.");
        var username = First("username", "bindUser", "user");
        if (authentication == "Basic" && Text("credentialSource") != "PamWebService" && string.IsNullOrWhiteSpace(username))
            yield return new("La autenticación LDAP Basic requiere un usuario de bind.");
        if (username.Length > 0 && !username.Contains('\\') && !username.Contains('@'))
        {
            if (authentication == "Kerberos" && string.IsNullOrWhiteSpace(Text("domainDns"))) yield return new("Kerberos requiere el dominio DNS del usuario.");
            if (authentication == "Ntlm" && string.IsNullOrWhiteSpace(First("domainNetbios", "domain"))) yield return new("NTLM requiere el dominio NetBIOS del usuario.");
        }
        if (Text("restAuthentication") is not ("" or "None" or "Basic" or "Bearer" or "ApiKey")) yield return new("La autenticación REST no es válida.");
        if (type == "GenericOdbc")
        {
            if (Text(OdbcConnectionConfiguration.ModeKey) is not ("" or OdbcConnectionConfiguration.ConnectionStringMode or OdbcConnectionConfiguration.FieldsMode))
                yield return new("El modo de conexión ODBC no es válido.");
            if (Text(OdbcConnectionConfiguration.AuthenticationKey) is not ("" or OdbcConnectionConfiguration.ConnectionStringMode or OdbcConnectionConfiguration.UserPassword))
                yield return new("La autenticación ODBC no es válida.");
        }
        if (Text("credentialSource") is not ("" or "Manual" or "PamWebService")) yield return new("El origen de credenciales no es válido.");
        if (SapRoleConnectionConfiguration.AppliesTo(type))
            foreach (var error in SapRoleConnectionConfiguration.Validate(configuration)) yield return error;
    }
}
