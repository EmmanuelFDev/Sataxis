using System.Data;
using System.Data.Odbc;
using System.Text;
using System.Text.RegularExpressions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

internal static class OdbcConnectorTransport
{
    internal const string ConnectionStringKey = "odbcConnectionString";
    internal const string UsernameKey = "username";
    internal const string PasswordKey = "password";
    private const string UsernameVariable = "{{username}}";
    private const string PasswordVariable = "{{password}}";
    private static readonly Regex VariablePattern = new(@"\{\{[^{}]*\}\}", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> CredentialAttributes = new(
        ["UID", "PWD", "User", "User ID", "UserID", "Username", "Password", "Passwd"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> DestinationAttributes = new(
        ["Driver", "DSN", "FileDSN", "SaveFile", "Server", "Servername", "ServerNode", "Host", "Hostname", "Data Source",
            "Address", "Addr", "Network Address", "System", "Port", "Database", "DatabaseName", "Initial Catalog", "DBQ",
            "Library", "Libraries", "DefaultLibraries", "Current Schema", "Protocol", "ServiceName", "Service Name"],
        StringComparer.OrdinalIgnoreCase);

    internal static OdbcConnection CreateConnection(IReadOnlyDictionary<string, string> configuration)
        => new(BuildConnectionString(configuration).ConnectionString) { ConnectionTimeout = 15 };

    internal static bool IsConnectionProperty(string type, string key)
        => type == TechnicalConnectionTypes.GenericOdbc
            && (key.Equals(ConnectionStringKey, StringComparison.OrdinalIgnoreCase)
                || key.Equals(PasswordKey, StringComparison.OrdinalIgnoreCase)
                || IsDefinitionProperty(key));

    internal static bool IsDefinitionProperty(string key)
        => key.Equals(OdbcConnectionConfiguration.AuthenticationKey, StringComparison.OrdinalIgnoreCase)
            || key.Equals(UsernameKey, StringComparison.OrdinalIgnoreCase)
            || OdbcConnectionConfiguration.DestinationFields.Contains(key, StringComparer.OrdinalIgnoreCase);

    internal static OdbcConnectionStringBuilder BuildConnectionString(IReadOnlyDictionary<string, string> configuration)
    {
        var authentication = configuration.GetValueOrDefault(OdbcConnectionConfiguration.AuthenticationKey);
        var usesLegacyCredentials = authentication == OdbcConnectionConfiguration.UserPassword;
        if (!usesLegacyCredentials && authentication is not (null or "" or OdbcConnectionConfiguration.ConnectionStringMode))
            throw new InvalidOperationException("La autenticación ODBC no es válida.");

        var mode = configuration.GetValueOrDefault(OdbcConnectionConfiguration.ModeKey);
        if (mode == OdbcConnectionConfiguration.FieldsMode)
        {
            var builder = BuildFromFields(configuration);
            if (usesLegacyCredentials) ApplyCredentials(builder, configuration, "UID", "PWD");
            return builder;
        }
        if (mode is not (null or "" or OdbcConnectionConfiguration.ConnectionStringMode))
            throw new InvalidOperationException("El modo de conexión ODBC no es válido.");

        var connectionString = configuration.GetValueOrDefault(ConnectionStringKey);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Configure la cadena de conexión ODBC protegida.");
        if (!usesLegacyCredentials && !connectionString.Contains(UsernameVariable, StringComparison.Ordinal)
            && !connectionString.Contains(PasswordVariable, StringComparison.Ordinal))
            return ParseConnectionString(connectionString);

        // Las llaves tienen significado para ODBC. El analizador recibe marcadores sin
        // llaves y los secretos se aplican al objeto ya parseado como valores completos.
        var usernameMarker = Guid.NewGuid().ToString("N");
        var passwordMarker = Guid.NewGuid().ToString("N");
        var declaredVariables = new HashSet<string>(StringComparer.Ordinal);
        var template = VariablePattern.Replace(connectionString, match =>
        {
            if (!declaredVariables.Add(match.Value))
                throw new InvalidOperationException("Cada variable de credenciales ODBC puede usarse una sola vez.");
            return match.Value switch
            {
                UsernameVariable => usernameMarker,
                PasswordVariable => passwordMarker,
                _ => throw new InvalidOperationException("La cadena ODBC sólo admite las variables {{username}} y {{password}}.")
            };
        });
        var parsed = ParseConnectionString(template);
        if (parsed.ContainsKey("SaveFile"))
            throw new InvalidOperationException("Retire SaveFile para usar las credenciales protegidas de SATAxis.");
        var (usernameKey, passwordKey) = ReadCredentialAttributes(parsed, usernameMarker, passwordMarker, declaredVariables, usesLegacyCredentials);
        if (usesLegacyCredentials && new[] { "Trusted_Connection", "Integrated Security" }.Any(key =>
                parsed.TryGetValue(key, out var value) && !new[] { "No", "False", "0" }.Contains(value.ToString()?.Trim(), StringComparer.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Desactive la autenticación integrada en la cadena ODBC para usar la cuenta técnica.");
        ApplyCredentials(parsed, configuration, usernameKey, passwordKey);
        return parsed;
    }

    private static OdbcConnectionStringBuilder BuildFromFields(IReadOnlyDictionary<string, string> configuration)
    {
        var driver = configuration.GetValueOrDefault(OdbcConnectionConfiguration.DriverKey)?.Trim() ?? "";
        var dsn = configuration.GetValueOrDefault(OdbcConnectionConfiguration.DsnKey)?.Trim() ?? "";
        EnsureDataSource(driver, dsn);
        var builder = new OdbcConnectionStringBuilder();
        try
        {
            if (driver.Length > 0) builder.Driver = driver;
            else builder.Dsn = dsn;
            AddIfPresent(OdbcConnectionConfiguration.ServerKey, "Server");
            AddIfPresent(OdbcConnectionConfiguration.DatabaseKey, "Database");
            var port = configuration.GetValueOrDefault(OdbcConnectionConfiguration.PortKey)?.Trim();
            if (!string.IsNullOrEmpty(port))
            {
                if (!int.TryParse(port, out var number) || number is < 1 or > 65535)
                    throw new InvalidOperationException("El puerto ODBC debe ser un número entre 1 y 65535.");
                builder["Port"] = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException("Los campos de conexión ODBC contienen un valor no válido.");
        }
        return builder;

        void AddIfPresent(string field, string attribute)
        {
            var value = configuration.GetValueOrDefault(field)?.Trim();
            if (!string.IsNullOrEmpty(value)) builder[attribute] = value;
        }
    }

    private static (string? Username, string? Password) ReadCredentialAttributes(
        OdbcConnectionStringBuilder builder, string usernameMarker, string passwordMarker, HashSet<string> declaredVariables,
        bool usesLegacyCredentials)
    {
        string? usernameKey = null;
        string? passwordKey = null;
        foreach (string key in builder.Keys)
        {
            var value = builder[key].ToString() ?? "";
            if (HasMarker(key) || (HasMarker(value) && value != usernameMarker && value != passwordMarker))
                throw new InvalidOperationException("La variable debe ocupar el valor completo de un atributo ODBC.");
            if (value == usernameMarker || value == passwordMarker)
            {
                if (DestinationAttributes.Contains(key))
                    throw new InvalidOperationException("Las variables de credenciales sólo se admiten en atributos de autenticación.");
                if (value == usernameMarker) usernameKey = key;
                else passwordKey = key;
            }
            else if (usesLegacyCredentials && CredentialAttributes.Contains(key))
                throw new InvalidOperationException("Use variables en la cadena ODBC para indicar el usuario y la contraseña de la pestaña Credenciales.");
        }

        if ((usernameKey is null && declaredVariables.Contains(UsernameVariable))
            || (passwordKey is null && declaredVariables.Contains(PasswordVariable)))
            throw new InvalidOperationException("Cada atributo ODBC que use una variable debe aparecer una sola vez.");
        if (usesLegacyCredentials)
        {
            usernameKey ??= "UID";
            passwordKey ??= "PWD";
        }
        if (usernameKey is not null && usernameKey.Equals(passwordKey, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Indique atributos distintos para el usuario y la contraseña ODBC.");
        return (usernameKey, passwordKey);

        bool HasMarker(string value) => value.Contains(usernameMarker, StringComparison.Ordinal) || value.Contains(passwordMarker, StringComparison.Ordinal);
    }

    private static void ApplyCredentials(OdbcConnectionStringBuilder builder, IReadOnlyDictionary<string, string> configuration,
        string? usernameKey, string? passwordKey)
    {
        var username = configuration.GetValueOrDefault(UsernameKey);
        var password = configuration.GetValueOrDefault(PasswordKey);
        if (usernameKey is not null && string.IsNullOrWhiteSpace(username))
            throw new InvalidOperationException("Ingrese el usuario técnico ODBC en Credenciales.");
        if (passwordKey is not null && string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Ingrese la contraseña ODBC en Credenciales.");
        try
        {
            if (usernameKey is not null) builder[usernameKey] = username!.Trim();
            if (passwordKey is not null) builder[passwordKey] = password!;
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException("El usuario o la contraseña ODBC contiene un valor no válido.");
        }
    }

    internal static OdbcConnectionStringBuilder ParseConnectionString(string connectionString)
    {
        OdbcConnectionStringBuilder builder;
        try { builder = new OdbcConnectionStringBuilder(connectionString); }
        catch (ArgumentException)
        {
            throw new InvalidOperationException("La cadena de conexión ODBC no tiene un formato válido.");
        }

        EnsureDataSource(builder.Driver, builder.Dsn);
        return builder;
    }

    private static void EnsureDataSource(string driver, string dsn)
    {
        if (string.IsNullOrWhiteSpace(driver) == string.IsNullOrWhiteSpace(dsn))
            throw new InvalidOperationException("Indique un controlador ODBC o un DSN.");
    }

    internal static string ReadDestination(OdbcConnection connection)
    {
        var parts = new[] { connection.Driver, connection.DataSource, connection.Database };
        if (parts.Any(string.IsNullOrWhiteSpace))
            return string.Empty;
        return System.Text.Json.JsonSerializer.Serialize(parts);
    }

    internal static void Bind(OdbcCommand odbc, IReadOnlyList<ExternalSqlParameter> parameters)
    {
        var byName = parameters.ToDictionary(parameter => parameter.Name, StringComparer.OrdinalIgnoreCase);
        var (text, positions) = BindText(odbc.CommandText, byName);
        odbc.CommandText = text;
        foreach (var parameter in positions)
        {
            var type = parameter.SqlType switch
            {
                SqlDbType.NVarChar => OdbcType.NVarChar,
                SqlDbType.BigInt => OdbcType.BigInt,
                SqlDbType.Bit => OdbcType.Bit,
                SqlDbType.UniqueIdentifier => OdbcType.UniqueIdentifier,
                SqlDbType.DateTime2 => OdbcType.DateTime,
                _ => throw new InvalidOperationException("El parámetro no tiene un tipo ODBC admitido.")
            };
            odbc.Parameters.Add(new OdbcParameter(parameter.Name, type, parameter.Size) { Value = parameter.Value });
        }
    }

    internal static (string Text, IReadOnlyList<ExternalSqlParameter> Positions) BindText(
        string statement, IReadOnlyDictionary<string, ExternalSqlParameter> parameters)
    {
        var result = new StringBuilder(statement.Length);
        var positions = new List<ExternalSqlParameter>();
        for (var index = 0; index < statement.Length;)
        {
            var current = statement[index];
            var next = index + 1 < statement.Length ? statement[index + 1] : '\0';
            if (current is '\'' or '"' or '[')
            {
                var start = index++;
                var closing = current == '[' ? ']' : current;
                var closed = false;
                while (index < statement.Length)
                {
                    if (statement[index++] != closing) continue;
                    if (index < statement.Length && statement[index] == closing) { index++; continue; }
                    closed = true;
                    break;
                }
                if (!closed) throw new InvalidOperationException("El comando ODBC contiene un literal o identificador sin cerrar.");
                result.Append(statement, start, index - start);
            }
            else if (current == '-' && next == '-')
            {
                var start = index;
                while (index < statement.Length && statement[index] is not ('\r' or '\n')) index++;
                result.Append(statement, start, index - start);
            }
            else if (current == '/' && next == '*')
            {
                var start = index;
                index += 2;
                var depth = 1;
                while (depth > 0 && index < statement.Length - 1)
                {
                    if (statement[index] == '/' && statement[index + 1] == '*') { depth++; index += 2; }
                    else if (statement[index] == '*' && statement[index + 1] == '/') { depth--; index += 2; }
                    else index++;
                }
                if (depth != 0) throw new InvalidOperationException("El comando ODBC contiene un comentario sin cerrar.");
                result.Append(statement, start, index - start);
            }
            else if (current == '@')
            {
                var start = index++;
                if (next == '@')
                {
                    index++;
                    while (index < statement.Length && IsIdentifierPart(statement[index])) index++;
                    result.Append(statement, start, index - start);
                    continue;
                }
                while (index < statement.Length && IsIdentifierPart(statement[index])) index++;
                var name = statement[start..index];
                if (!parameters.TryGetValue(name, out var parameter))
                    throw new InvalidOperationException("El comando ODBC utiliza un parámetro que SATAxis no reconoce.");
                positions.Add(parameter);
                result.Append('?');
            }
            else if (current == '?')
                throw new InvalidOperationException("Use los parámetros con nombre de SATAxis en los comandos ODBC.");
            else
            {
                result.Append(current);
                index++;
            }
        }
        return (result.ToString(), positions);
    }

    private static bool IsIdentifierPart(char value) => char.IsLetterOrDigit(value) || value is '_' or '#' or '$';
}
