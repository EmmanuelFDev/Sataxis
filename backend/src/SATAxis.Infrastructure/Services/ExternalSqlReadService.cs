using System.Data;
using System.Data.Common;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExternalSqlReadService : IExternalSqlReadService
{
    private const int PreviewSampleSize = 10;

    private DbConnection CreateConnection(IReadOnlyDictionary<string, string> configuration)
    {
        if (!_odbc) return new SqlConnection(BuildConnectionString(configuration));
        if (First(configuration, "accountSource") != "Custom"
            || ReadMechanisms(configuration).Any(mechanism => mechanism.Kind != "SqlCustomCommand"))
            throw new InvalidOperationException("ODBC requiere consultas de Cuentas y mecanismos SQL personalizados.");
        return OdbcConnectorTransport.CreateConnection(configuration);
    }

    private static void ValidateOdbcInventorySchema(DbDataReader reader)
    {
        var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
        foreach (var name in new[] { "UserName", "ExternalAccountId", "AccessCode" })
        {
            if (columns.Count(column => column.Equals(name, StringComparison.OrdinalIgnoreCase)) != 1)
                throw new InvalidOperationException($"El inventario ODBC debe devolver una única columna {name}.");
        }
    }
    private async Task<ExternalSqlPreviewResult> PreviewCoreAsync(
        IReadOnlyDictionary<string, object?> configuration,
        CancellationToken cancellationToken = default
    )
    {
        var config = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in configuration)
        {
            if (item.Value is not null)
            {
                config[item.Key] = Convert.ToString(item.Value)?.Trim() ?? string.Empty;
            }
        }

        var plans = BuildInventoryPlans(config, PreviewSampleSize, null);
        var names = ReadMechanisms(config).ToDictionary(x => x.Id, x => x.Name);
        var rows = new List<IReadOnlyDictionary<string, object?>>(PreviewSampleSize * plans.Count);

        await using var connection = CreateConnection(config);
        await ExternalSqlCommand.OpenAsync(connection, cancellationToken);
        if (connection is SqlConnection sql) await ValidateNativeVisibilityAsync(sql, config, cancellationToken);
        var accountSample = await ReadAccountPreviewAsync(connection, config, cancellationToken);
        foreach (var plan in plans)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = plan.Query;
            AddInventoryParameters(command, config);
            command.CommandType = CommandType.Text;
            command.CommandTimeout = 30;
            if (_odbc && command.Parameters.Count == 0)
                ExternalSqlCommand.Bind(command, []);
            using var cancellation = ExternalSqlCommand.CancelOnRequest(command, cancellationToken);
            await using var reader = await ExternalSqlCommand.ExecuteReaderAsync(command,
                CommandBehavior.SequentialAccess | CommandBehavior.SingleResult, cancellationToken);
            if (_odbc) ValidateOdbcInventorySchema(reader);
            var sampled = 0;
            while (sampled++ < PreviewSampleSize && await reader.ReadAsync(cancellationToken))
            {
                var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Mecanismo"] = plan.MechanismId.HasValue && names.TryGetValue(plan.MechanismId.Value, out var name)
                        ? name : plan.Kind
                };
                for (var i = 0; i < reader.FieldCount; i++)
                    row[reader.GetName(i)] = await reader.IsDBNullAsync(i, cancellationToken) ? null : reader.GetValue(i);
                rows.Add(row);
            }
        }

        return new ExternalSqlPreviewResult(
            rows,
            connection.DataSource,
            connection.Database,
            new[] { "Conexión SQL abierta.", "Consulta de solo lectura validada y ejecutada.",
                $"Muestra de hasta {PreviewSampleSize} Cuentas y hasta {PreviewSampleSize} accesos por mecanismo; los contadores describen la muestra.",
                accountSample is null ? "El origen personalizado no declara enumeración de Cuentas; la cantidad de usuarios no está disponible." : "Cuentas consultadas por separado de sus accesos.",
                "Muestra normalizada sin datos simulados." }) { AccountSample = accountSample };
    }

    public async Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesAsync(
        string configurationJson,
        CancellationToken cancellationToken = default
    )
    {
        return await ReadAccessesCoreAsync(configurationJson, null, cancellationToken);
    }

    public async Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesForExternalAccountIdsAsync(
        string configurationJson,
        IReadOnlyCollection<string> externalAccountIds,
        CancellationToken cancellationToken = default
    )
    {
        if (externalAccountIds.Count == 0 || externalAccountIds.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 512))
        {
            throw new ArgumentException("La lectura SQL acotada requiere IDs externos de Cuenta válidos.", nameof(externalAccountIds));
        }
        return await ReadAccessesCoreAsync(configurationJson,
            externalAccountIds.Distinct(StringComparer.Ordinal).ToArray(), cancellationToken);
    }

    private async Task<IReadOnlyList<ExternalSqlAccessObservation>> ReadAccessesUnrecordedAsync(
        string configurationJson,
        IReadOnlyList<string>? externalAccountIds,
        CancellationToken cancellationToken
    )
    {
        var config = ParseConfiguration(configurationJson);
        var observations = new List<ExternalSqlAccessObservation>();

        await using var connection = CreateConnection(config);
        await ExternalSqlCommand.OpenAsync(connection, cancellationToken);
        if (connection is SqlConnection sql) await ValidateNativeVisibilityAsync(sql, config, cancellationToken);
        var batches = externalAccountIds is null
            ? new IReadOnlyList<string>?[] { null }
            : externalAccountIds.Chunk(500).Select(x => (IReadOnlyList<string>?)x).ToArray();
        var mechanisms = ReadMechanisms(config).Where(x => x.Enabled).ToArray();
        var complete = true;
        foreach (var batch in batches)
        {
            var parameters = batch?.Select((_, index) => $"@SataxisExternalAccountId{index}").ToArray();
            foreach (var plan in BuildInventoryPlans(config, 50000, parameters))
            {
            await using var command = connection.CreateCommand();
            command.CommandText = plan.Query;
            AddInventoryParameters(command, config);
            command.CommandType = CommandType.Text;
            command.CommandTimeout = 120;
            if (batch is not null)
            {
                ExternalSqlCommand.Bind(command, batch.Select((id, index) =>
                    new ExternalSqlParameter(parameters![index], SqlDbType.NVarChar, id, 512)).ToArray());
            }
            if (_odbc && command.Parameters.Count == 0)
                ExternalSqlCommand.Bind(command, []);
            using var cancellation = ExternalSqlCommand.CancelOnRequest(command, cancellationToken);
            await using var reader = await ExternalSqlCommand.ExecuteReaderAsync(command,
                _odbc ? CommandBehavior.Default : CommandBehavior.SingleResult, cancellationToken);
            if (_odbc) ValidateOdbcInventorySchema(reader);
            var custom = plan.Kind == "SqlCustomCommand";
            var tableMechanism = plan.Kind == "SqlEntitlementTable"
                ? mechanisms.SingleOrDefault(x => x.Id == plan.MechanismId) : null;
            if (tableMechanism is not null && !string.IsNullOrWhiteSpace(tableMechanism.ApplicationColumn)
                && Enumerable.Range(0, reader.FieldCount).Count(index => reader.GetName(index).Equals("ApplicationCode", StringComparison.OrdinalIgnoreCase)) != 1)
                throw new InvalidOperationException("El inventario de la tabla SQL debe devolver una única columna ApplicationCode con el identificador externo, incluso sin filas.");
            var scopeColumn = Enumerable.Range(0, reader.FieldCount).Count(index => reader.GetName(index).Equals("ExternalScope", StringComparison.OrdinalIgnoreCase));
            if (custom && (scopeColumn > 1 || scopeColumn == 0 && First(config, "_sataxisRequireCustomAccessScope") == "true"))
                throw new InvalidOperationException("El inventario SQL personalizado no acredita los ámbitos del catálogo: debe devolver una única columna ExternalScope, incluso sin filas.");
            var queryRows = 0;
            while (observations.Count < 50000 && await reader.ReadAsync(cancellationToken))
            {
                queryRows++;
                var applicationCode = ReadString(reader, "ApplicationCode") ?? string.Empty;
                var accessCode = ReadString(reader, "AccessCode") ?? string.Empty;
                var externalReferenceType = plan.Kind ?? ReadString(reader, "ExternalReferenceType");
                var userName = ReadString(reader, "UserName", "SqlUserName", "LoginName", "AccountName") ?? string.Empty;
                var externalAccountId = ReadString(reader, "ExternalAccountId") ?? string.Empty;
                if (batch is not null && (string.IsNullOrWhiteSpace(externalAccountId)
                    || !batch.Contains(externalAccountId, StringComparer.Ordinal)))
                    throw new InvalidOperationException("La consulta SQL acotada devolvió una Cuenta sin ID externo o fuera de los IDs solicitados.");
                if (string.IsNullOrWhiteSpace(userName))
                {
                    throw new InvalidOperationException("La consulta de inventario SQL devolvió una fila sin UserName.");
                }
                if (string.IsNullOrWhiteSpace(externalAccountId))
                    throw new InvalidOperationException("La consulta de inventario SQL devolvió una fila sin ExternalAccountId.");
                if (string.IsNullOrWhiteSpace(accessCode))
                    throw new InvalidOperationException("La consulta de inventario SQL devolvió una fila sin AccessCode; una Cuenta sin accesos no debe devolver filas.");
                if (string.IsNullOrWhiteSpace(externalReferenceType))
                    throw new InvalidOperationException("No se pudo atribuir la fila de inventario SQL a un tipo de mecanismo.");
                var externalScope = custom ? SqlCustomAccessIdentity.Normalize(ReadString(reader, "ExternalScope")) : string.Empty;
                if (tableMechanism is not null && !string.IsNullOrWhiteSpace(tableMechanism.ApplicationColumn))
                {
                    applicationCode = SqlTableApplicationIdentifier.Normalize(applicationCode, tableMechanism.ApplicationIdentifierType);
                    externalScope = SqlTableApplicationIdentifier.Scope(tableMechanism, applicationCode);
                }
                if (externalScope.Length > 256)
                    throw new InvalidOperationException("El ámbito devuelto por el inventario SQL supera los 256 caracteres admitidos.");
                observations.Add(new ExternalSqlAccessObservation(
                    userName,
                    applicationCode,
                    accessCode,
                    custom || tableMechanism is not null ? "SQL:" + JsonSerializer.Serialize(new[] { userName, externalAccountId, applicationCode,
                        plan.MechanismId?.ToString("D"), accessCode, externalScope }) : $"SQL:{userName}:{applicationCode}:{accessCode}",
                    externalReferenceType,
                    string.IsNullOrEmpty(externalScope) ? null : externalScope)
                {
                    ExternalAccountId = externalAccountId,
                    AccessMechanismId = plan.MechanismId ?? mechanisms.SingleOrDefault(x => x.Kind == externalReferenceType)?.Id,
                    AccessRight = ReadString(reader, "AccessRight") ?? "",
                    DirectPresent = ReadString(reader, "DirectPresent") != "0",
                    InheritedPresent = ReadString(reader, "InheritedPresent") == "1"
                });
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (_odbc && observations.Count < 50000 && await reader.NextResultAsync(cancellationToken))
                throw new InvalidOperationException("El inventario ODBC debe devolver un único conjunto de resultados.");
            if (queryRows >= 50000 || observations.Count >= 50000) complete = false;
            if (observations.Count >= 50000) break;
            }
            if (observations.Count >= 50000) break;
        }

        return observations.Select(row => row with { CoverageComplete = complete }).ToArray();
    }

    internal static string BuildReadOnlyAccessQuery(
        IReadOnlyDictionary<string, string> config,
        int maximumRows,
        IReadOnlyList<string>? accountParameters = null
    ) => BuildInventoryPlans(config, maximumRows, accountParameters).First().Query;

    private static IReadOnlyList<ConnectorAccessMechanismConfiguration> ReadMechanisms(IReadOnlyDictionary<string, string> config)
        => string.IsNullOrWhiteSpace(First(config, "mechanisms")) ? []
            : JsonSerializer.Deserialize<ConnectorAccessMechanismConfiguration[]>(First(config, "mechanisms")!, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];

    internal static bool HasExhaustiveInventory(IReadOnlyDictionary<string, string> config)
    {
        try { return BuildInventoryPlans(config, 50000, null).Count > 0; }
        catch (InvalidOperationException) { return false; }
    }

    private static IReadOnlyList<SqlInventoryPlan> BuildInventoryPlans(
        IReadOnlyDictionary<string, string> config, int maximumRows, IReadOnlyList<string>? accounts)
    {
        if (!string.IsNullOrWhiteSpace(First(config, "accessQuery"))
            || !string.IsNullOrWhiteSpace(First(config, "scopedAccessQuery")))
            throw new InvalidOperationException("Las consultas de inventario SQL deben definirse dentro de cada mecanismo de acceso.");
        var source = First(config, "accountSource") ?? "Native";
        var mechanisms = ReadMechanisms(config).Where(x => x.Enabled).ToArray();
        if (mechanisms.GroupBy(x => x.Kind, StringComparer.Ordinal).Any(group => group.Count() > 1))
            throw new InvalidOperationException(ConnectorAccessMechanisms.DuplicateMechanismTypeMessage);
        var plans = new List<SqlInventoryPlan>();
        if (source == "Native")
        {
            foreach (var kind in new[] { "SqlDatabaseRole", "SqlObjectGrant" })
            {
                var mechanism = mechanisms.SingleOrDefault(x => x.Kind == kind);
                if (mechanism is null || string.IsNullOrWhiteSpace(mechanism.AccessQuery))
                    plans.Add(new SqlInventoryPlan(SqlNativeInventoryQuery.Build(maximumRows, accounts, kind),
                        mechanism?.Id, kind));
            }
        }
        foreach (var mechanism in mechanisms)
        {
            if (!string.IsNullOrWhiteSpace(mechanism.AccessQuery))
            {
                const string marker = "{{SATAxisExternalAccountIdParameters}}";
                if (string.IsNullOrWhiteSpace(mechanism.ScopedAccessQuery)
                    || !mechanism.ScopedAccessQuery.Contains(marker, StringComparison.Ordinal))
                    throw new InvalidOperationException($"El mecanismo «{mechanism.Name}» no tiene consulta de inventario acotada por ID externo.");
                var scopedCheck = mechanism.ScopedAccessQuery.Trim()
                    .Replace(marker, "@SataxisExternalAccountId0", StringComparison.Ordinal);
                ValidateReadOnlyQuery(scopedCheck);
                if (SqlReadOnlyStatementValidator.ValidateExhaustiveInventory(scopedCheck) is { } scopedCoverageError)
                    throw new InvalidOperationException(scopedCoverageError);
                var query = accounts is null ? mechanism.AccessQuery : mechanism.ScopedAccessQuery;
                query = query.Trim();
                if (accounts is not null)
                {
                    query = query.Replace(marker, string.Join(", ", accounts), StringComparison.Ordinal);
                }
                ValidateReadOnlyQuery(query);
                if (SqlReadOnlyStatementValidator.ValidateExhaustiveInventory(query) is { } coverageError)
                    throw new InvalidOperationException(coverageError);
                plans.Add(new SqlInventoryPlan(query, mechanism.Id, mechanism.Kind));
            }
            else if (mechanism.Kind == "SqlEntitlementTable" && (source is "Native" or "SqlTable"))
            {
                var query = SqlTableInventoryQuery.Build(config, mechanism, maximumRows, accounts)
                    .Replace("@SataxisActiveValue", $"@SataxisActive{mechanism.Id:N}", StringComparison.Ordinal);
                plans.Add(new SqlInventoryPlan(query, mechanism.Id, mechanism.Kind));
            }
            else if (mechanism.Kind is not ("SqlDatabaseRole" or "SqlObjectGrant") || source != "Native")
                throw new InvalidOperationException($"El mecanismo «{mechanism.Name}» no tiene inventario completo y acotado.");
        }
        if (plans.Count == 0)
            throw new InvalidOperationException("El Conector SQL no tiene mecanismos con inventario de accesos disponible.");
        return plans;
    }

    private sealed record SqlInventoryPlan(string Query, Guid? MechanismId, string? Kind);

    private static void AddInventoryParameters(DbCommand command, IReadOnlyDictionary<string, string> config)
    {
        if (command is not SqlCommand sql) return;
        foreach (var mechanism in ReadMechanisms(config).Where(x => x.Enabled && x.Kind == "SqlEntitlementTable"))
            sql.Parameters.Add(new SqlParameter($"@SataxisActive{mechanism.Id:N}", SqlDbType.NVarChar, 4000) { Value = mechanism.ActiveValue });
    }

    private static bool UsesNativeInventory(IReadOnlyDictionary<string, string> config)
        => string.Equals(First(config, "accountSource") ?? "Native", "Native", StringComparison.OrdinalIgnoreCase);

    private static async Task ValidateNativeVisibilityAsync(SqlConnection connection, IReadOnlyDictionary<string, string> config, CancellationToken token)
    {
        if (!UsesNativeInventory(config)) return;
        await using var check = new SqlCommand("SELECT HAS_PERMS_BY_NAME(DB_NAME(),'DATABASE','VIEW DEFINITION');", connection);
        if (await check.ExecuteScalarAsync(token) is not int allowed || allowed != 1)
            throw new InvalidOperationException("El inventario SQL nativo requiere VIEW DEFINITION; no se acreditó cobertura de metadatos.");
    }

    private static void ValidateReadOnlyQuery(string query)
    {
        if (SqlReadOnlyStatementValidator.Validate(query) is { } error)
            throw new InvalidOperationException(error);
    }

    private static string BuildConnectionString(
        IReadOnlyDictionary<string, string> config
    )
    {
        var explicitConnectionString = First(config, "connectionString", "sqlConnectionString");
        var builder = string.IsNullOrWhiteSpace(explicitConnectionString)
            ? new SqlConnectionStringBuilder()
            : new SqlConnectionStringBuilder(explicitConnectionString);

        var server = First(config, "sqlServer", "sqlServerName", "serverName", "server", "dataSource", "host");
        var database = First(config, "sqlDatabase", "sqlDatabaseName", "databaseName", "database", "initialCatalog");
        if (!string.IsNullOrWhiteSpace(server))
        {
            builder.DataSource = server.Trim();
        }
        if (!string.IsNullOrWhiteSpace(database))
        {
            builder.InitialCatalog = database.Trim();
        }
        if (string.IsNullOrWhiteSpace(builder.DataSource))
        {
            throw new InvalidOperationException("Servidor SQL es obligatorio.");
        }
        if (string.IsNullOrWhiteSpace(builder.InitialCatalog))
        {
            throw new InvalidOperationException("Base de datos SQL es obligatoria.");
        }

        builder.IntegratedSecurity = ReadBoolean(config, true, "sqlIntegratedSecurity", "integratedSecurity", "trustedConnection");
        builder.Encrypt = ReadBoolean(config, false, "sqlEncrypt", "encrypt");
        builder.TrustServerCertificate = ReadBoolean(config, true, "sqlTrustServerCertificate", "trustServerCertificate");
        builder.ConnectTimeout = Math.Clamp(ReadInt(config, 15, "connectTimeout", "sqlConnectTimeout"), 5, 120);
        builder.ApplicationName = "SATAxis Enterprise External Read";
        builder.Pooling = true;

        if (!builder.IntegratedSecurity)
        {
            builder.UserID = First(config, "username", "credentialUsername", "user", "manualUsername", "sqlUsername")
                ?? throw new InvalidOperationException("Usuario SQL es obligatorio cuando no se usa seguridad integrada.");
            builder.Password = First(config, "password", "credentialPassword", "manualPassword", "sqlPassword") ?? string.Empty;
        }

        return builder.ConnectionString;
    }

    private static Dictionary<string, string> ParseConfiguration(
        string json
    )
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json))
        {
            return result;
        }
        using var document = JsonDocument.Parse(json);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            result[property.Name] = property.Value.ValueKind == JsonValueKind.String
                ? property.Value.GetString() ?? string.Empty
                : property.Value.ToString();
        }
        return result;
    }

    private static string? ReadString(
        IDataRecord row,
        params string[] names
    )
    {
        foreach (var name in names)
        {
            for (var i = 0; i < row.FieldCount; i++)
            {
                if (!string.Equals(row.GetName(i), name, StringComparison.OrdinalIgnoreCase) || row.IsDBNull(i))
                {
                    continue;
                }
                return Convert.ToString(row.GetValue(i))?.Trim();
            }
        }
        return null;
    }

    private static string? First(
        IReadOnlyDictionary<string, string> config,
        params string[] keys
    )
    {
        foreach (var key in keys)
        {
            if (config.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }
        return null;
    }

    private static bool ReadBoolean(
        IReadOnlyDictionary<string, string> config,
        bool fallback,
        params string[] keys
    )
    {
        var value = First(config, keys);
        if (value is null)
        {
            return fallback;
        }
        if (bool.TryParse(value, out var parsed))
        {
            return parsed;
        }
        return value is "1" or "yes" or "si" or "sí" or "on";
    }

    private static int ReadInt(
        IReadOnlyDictionary<string, string> config,
        int fallback,
        params string[] keys
    )
    {
        return int.TryParse(First(config, keys), out var value) ? value : fallback;
    }
}
