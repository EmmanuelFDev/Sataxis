using System.Data;
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Data.SqlClient;
using SATAxis.Application.AccountDiscovery;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExternalSqlReadService
{
    /// <summary>
    /// Enumera todas las identidades del origen. No recibe Personas, nombres candidatos
    /// ni permisos. El consumidor sólo acredita completitud al terminar el recorrido.
    /// </summary>
    private async IAsyncEnumerable<EnumeratedAccountIdentity> EnumerateAccountIdentitiesCoreAsync(
        string configurationJson, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var configuration = ParseConfiguration(configurationJson);
        var source = First(configuration, "accountSource") ?? "Native";
        var query = BuildAccountEnumerationQuery(configuration);
        await using var connection = CreateConnection(configuration);
        await ExternalSqlCommand.OpenAsync(connection, cancellationToken);
        if (source == "Native" && connection is SqlConnection nativeSql)
        {
            await using var visibility = new SqlCommand("SELECT HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','VIEW DEFINITION');", nativeSql);
            if (await visibility.ExecuteScalarAsync(cancellationToken) is not int allowed || allowed != 1)
                throw new InvalidOperationException("La enumeración SQL nativa requiere VIEW DEFINITION; no se acreditó cobertura de identidades.");
        }
        var continuity = connection is SqlConnection sql
            ? await AccountIdentityContinuity.ReadSqlProofAsync(sql, configuration, cancellationToken) : "{}";
        await using var command = connection.CreateCommand();
        command.CommandText = query;
        command.CommandTimeout = 120;
        if (_odbc) ExternalSqlCommand.Bind(command, []);
        using var cancellation = ExternalSqlCommand.CancelOnRequest(command, cancellationToken);
        await using var reader = await ExternalSqlCommand.ExecuteReaderAsync(command, CommandBehavior.SequentialAccess, cancellationToken);
        if (reader.FieldCount is < 2 or > 3 || reader.GetName(0) != "ExternalAccountId" || reader.GetName(1) != "AccountName"
            || reader.FieldCount == 3 && reader.GetName(2) != "AccountKind")
            throw new InvalidOperationException("La enumeración debe devolver ExternalAccountId, AccountName y, opcionalmente, AccountKind, en ese orden.");
        var identities = new HashSet<string>(StringComparer.Ordinal);
        while (await reader.ReadAsync(cancellationToken))
        {
            var id = reader.IsDBNull(0) ? "" : Convert.ToString(reader.GetValue(0), CultureInfo.InvariantCulture) ?? "";
            var name = reader.IsDBNull(1) ? "" : reader.GetString(1);
            var kind = reader.FieldCount == 3 && !reader.IsDBNull(2) ? reader.GetString(2) : "Account";
            if (string.IsNullOrWhiteSpace(id) || id.Length > 512 || string.IsNullOrWhiteSpace(name)
                || name.Length > AccountNamePolicyTemplate.MaximumValueLength || !identities.Add(id))
                throw new InvalidOperationException("La enumeración devolvió una identidad inválida o un ID externo repetido; la cobertura quedó incompleta.");
            if (kind is not ("Account" or "Group" or "System"))
                throw new InvalidOperationException("La enumeración devolvió un tipo de identidad no admitido.");
            yield return new EnumeratedAccountIdentity(id, name, kind) { ContinuityEvidenceJson = continuity };
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (await reader.NextResultAsync(cancellationToken))
            throw new InvalidOperationException("La enumeración de Cuentas debe devolver un único conjunto de resultados.");
    }

    internal static string BuildAccountEnumerationQuery(IReadOnlyDictionary<string, string> configuration)
    {
        var source = First(configuration, "accountSource") ?? "Native";
        if (source == "Native")
            return """
                SELECT CONCAT(principal_id,N':',CONVERT(varchar(256),sid,1),N':',CONVERT(varchar(33),create_date,126)) AS ExternalAccountId,
                    name AS AccountName,
                    CASE WHEN principal_id <= 4 THEN N'System' WHEN type IN ('G','X') THEN N'Group' ELSE N'Account' END AS AccountKind
                FROM sys.database_principals WHERE type IN ('S','U','G','E','X');
                """;
        if (source == "SqlTable")
        {
            string Identifier(string key, string fallback = "")
            {
                var value = First(configuration, key) ?? fallback;
                if (string.IsNullOrWhiteSpace(value) || value.Length > 128 || value.Any(char.IsControl))
                    throw new InvalidOperationException("El identificador de tabla o columna de Cuentas no es válido.");
                return "[" + value.Replace("]", "]]", StringComparison.Ordinal) + "]";
            }
            return $"SELECT CONVERT(nvarchar(max), {Identifier("accountIdColumn", "Id")}) AS ExternalAccountId, "
                + $"CONVERT(nvarchar(max), {Identifier("accountNameColumn", "UserName")}) AS AccountName "
                + $"FROM {Identifier("accountTableSchema", "dbo")}.{Identifier("accountTable")};";
        }
        if (source == "Custom")
        {
            var query = First(configuration, "accountEnumerationQuery");
            if (string.IsNullOrWhiteSpace(query))
                throw new InvalidOperationException("El origen personalizado requiere una consulta explícita de enumeración completa de Cuentas.");
            ValidateReadOnlyQuery(query);
            if (SqlReadOnlyStatementValidator.ValidateExhaustiveInventory(query) is { } incomplete)
                throw new InvalidOperationException(incomplete);
            return query;
        }
        throw new InvalidOperationException("El origen de Cuentas no admite enumeración SQL.");
    }
}
