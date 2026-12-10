using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace SATAxis.Infrastructure.Services;

internal static class SqlNativeAccessExecutor
{
    internal static async Task<AccessImpactService.PlatformExecutionResult> ExecuteAsync(string connectionString,
        SqlNativeAccessTarget target, string operation, IDictionary<string, string> payload, int timeout,
        Action mutationStarted, Func<SqlNativeAccessObservation, Task> resolved, CancellationToken token,
        AccessImpactService.TechnicalAccessRuntimeCommand? commands = null,
        Func<CancellationToken, Task>? beforeMutation = null)
    {
        var builder = new SqlConnectionStringBuilder(connectionString) { Pooling = false };
        await using var connection = new SqlConnection(builder.ConnectionString);
        await connection.OpenAsync(token);
        if (operation is "Query" or "Verify")
        {
            var observation = await SqlNativeAccessReader.ReadAsync(connection, null, target, timeout, token);
            await resolved(observation);
            await CheckCustomReadAsync(connection, null, operation == "Query" ? commands?.QueryCommandTemplate : commands?.VerificationCommandTemplate,
                target, observation, payload, timeout, token);
            var expected = payload.TryGetValue("expectedPermissionState", out var state) ? state != "Absent" : true;
            var evidence = Evidence(target, observation, null, operation, false);
            return operation == "Query" || observation.DirectPresent == expected
                ? AccessImpactService.PlatformExecutionResult.Success("Se consultó la asignación SQL nativa.", evidence) with { Executed = false }
                : AccessImpactService.PlatformExecutionResult.VerificationFailed("La asignación SQL directa no coincide con el estado esperado.", evidence);
        }
        if (operation is not ("Grant" or "Revoke" or "Rollback"))
            return AccessImpactService.PlatformExecutionResult.Failed("La operación SQL nativa no está admitida.");

        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(IsolationLevel.Serializable, token);
        try
        {
            // Serializa operaciones de SATAxis sobre el mismo destino. Los cambios ajenos
            // siguen controlados por la lectura y verificación dentro de la transacción.
            await using (var gate = new SqlCommand("DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=@Key,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=10000; IF @r<0 THROW 51000,N'No se obtuvo el bloqueo del acceso SQL.',1;", connection, transaction))
            {
                gate.Parameters.Add("@Key", SqlDbType.NVarChar, 255).Value = "SATAxis:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(target.AccountName + "|" + target.ResourceReference + "|" + target.AccessRight)));
                await gate.ExecuteNonQueryAsync(token);
            }
            var previous = await SqlNativeAccessReader.ReadAsync(connection, transaction, target, timeout, token);
            await resolved(previous);
            await CheckCustomReadAsync(connection, transaction, commands?.QueryCommandTemplate, target, previous, payload, timeout, token);
            if (previous.DirectState is "D" or "W" || previous.HasColumnPermissions)
                throw new InvalidOperationException("El destino contiene DENY, GRANT OPTION o permisos por columna. Esta operación sólo administra GRANT simples sobre tablas completas y conserva esos estados.");
            var desired = operation == "Grant";
            if (operation == "Rollback")
            {
                if (!payload.TryGetValue("sqlNativePrevious", out var snapshot)
                    || JsonSerializer.Deserialize<SqlNativeAccessObservation>(snapshot) is not { } original
                    || original.AccountIdentity != previous.AccountIdentity || original.ResourceIdentity != previous.ResourceIdentity
                    || !payload.TryGetValue("sqlNativeAfterState", out var after) || after != previous.DirectState)
                    throw new InvalidOperationException("La reversión requiere la fotografía de esta ejecución y el estado posterior sin cambios ajenos.");
                desired = original.DirectPresent;
            }
            else
            {
                payload["sqlNativePrevious"] = JsonSerializer.Serialize(previous);
                payload["previousStatus"] = previous.DirectPresent ? "Present" : "Absent";
            }
            if (previous.DirectPresent == desired)
            {
                await transaction.CommitAsync(token);
                payload["sqlNativeAfterState"] = previous.DirectState;
                return AccessImpactService.PlatformExecutionResult.Success("La asignación directa SQL ya tenía el estado solicitado.", Evidence(target, previous, previous, operation, false)) with { Executed = false };
            }
            var account = Quote(previous.AccountName);
            var customSql = operation == "Rollback" ? commands?.RollbackCommandTemplate
                : desired ? commands?.GrantCommandTemplate : commands?.RevokeCommandTemplate;
            var sql = !string.IsNullOrWhiteSpace(customSql) ? customSql : target.Mechanism == "SqlDatabaseRole"
                ? $"ALTER ROLE {Quote(previous.ResourceName)} {(desired ? "ADD" : "DROP")} MEMBER {account};"
                : desired ? $"GRANT {target.AccessRight} ON OBJECT::{previous.ResourceName} TO {account};"
                    : $"REVOKE {target.AccessRight} ON OBJECT::{previous.ResourceName} FROM {account};";
            await using (var command = new SqlCommand(sql, connection, transaction) { CommandTimeout = timeout })
            {
                if (sql.Contains("{{", StringComparison.Ordinal))
                    throw new InvalidOperationException("SQL requiere parámetros tipados, no interpolación de texto.");
                if (!string.IsNullOrWhiteSpace(customSql))
                    AccessImpactService.AddSqlParameters(command, new Dictionary<string, string>(payload), target.AccountName,
                        target.ResourceReference, payload.TryGetValue("applicationCode", out var applicationCode) ? applicationCode : "");
                if (beforeMutation is not null) await beforeMutation(token);
                mutationStarted();
                await command.ExecuteNonQueryAsync(token);
            }
            var observed = await SqlNativeAccessReader.ReadAsync(connection, transaction,
                target with { ExpectedResourceIdentity = previous.ResourceIdentity }, timeout, token);
            await CheckCustomReadAsync(connection, transaction, commands?.VerificationCommandTemplate, target, observed, payload, timeout, token);
            if (observed.DirectPresent != desired)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return AccessImpactService.PlatformExecutionResult.VerificationFailed("SQL no confirmó la asignación directa; se revirtió la transacción.", Evidence(target, observed, previous, operation, true)) with { TransactionRolledBack = true };
            }
            await transaction.CommitAsync(token);
            payload["sqlNativeAfterState"] = observed.DirectState;
            return AccessImpactService.PlatformExecutionResult.Success(desired ? "Se asignó el acceso directo SQL y se verificó." : "Se retiró la asignación directa SQL y se conservaron los accesos heredados.", Evidence(target, observed, previous, operation, false));
        }
        catch (Exception exception)
        {
            if (exception is SqlException sqlError && sqlError.Errors.Cast<SqlError>().Any(error => error.Number == 1205)
                && transaction.Connection is null)
            {
                exception.Data["SATAxis.ExternalTransactionRolledBack"] = true;
                throw;
            }
            try
            {
                await transaction.RollbackAsync(CancellationToken.None);
                exception.Data["SATAxis.ExternalTransactionRolledBack"] = true;
            }
            catch (Exception rollbackError)
            {
                exception.Data["SATAxis.ExternalTransactionRolledBack"] = false;
                exception.Data["SATAxis.ExternalRollbackError"] = rollbackError;
            }
            if (token.IsCancellationRequested)
                throw new OperationCanceledException("La operación SQL fue cancelada; se descartó su conexión y se intentó revertir la transacción.", exception, token);
            throw;
        }
    }

    private static string Quote(string value) => "[" + value.Replace("]", "]]", StringComparison.Ordinal) + "]";

    private static async Task CheckCustomReadAsync(SqlConnection connection, SqlTransaction? transaction, string? query,
        SqlNativeAccessTarget target, SqlNativeAccessObservation observed, IDictionary<string, string> payload, int timeout, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(query)) return;
        if (query.Contains("{{", StringComparison.Ordinal) || SqlReadOnlyStatementValidator.Validate(query) is not null)
            throw new InvalidOperationException("La consulta SQL personalizada debe ser una sentencia de sólo lectura con parámetros tipados.");
        await using var command = new SqlCommand(query, connection, transaction) { CommandTimeout = timeout };
        AccessImpactService.AddSqlParameters(command, new Dictionary<string, string>(payload), target.AccountName,
            target.ResourceReference, payload.TryGetValue("applicationCode", out var applicationCode) ? applicationCode : "");
        var result = await SqlAccessPresenceReader.ReadAsync(command, target.ResourceReference, token);
        if (result.PermissionPresent != observed.DirectPresent)
            throw new InvalidOperationException("La consulta personalizada contradice la asignación directa informada por el catálogo SQL. La operación no se confirmó.");
    }

    internal static string Evidence(SqlNativeAccessTarget target, SqlNativeAccessObservation observed,
        SqlNativeAccessObservation? previous, string operation, bool rolledBack) => JsonSerializer.Serialize(new
        {
            executor = "SqlServer", mechanism = target.Mechanism, operation, accessRight = target.AccessRight,
            accountName = observed.AccountName, accountIdentity = observed.AccountIdentity,
            resourceName = observed.ResourceName, resourceIdentity = observed.ResourceIdentity,
            permissionPresent = observed.DirectPresent, directPresent = observed.DirectPresent,
            inheritedPresent = observed.InheritedPresent, effectivePresent = observed.EffectivePresent,
            effectiveMessage = observed.EffectiveMessage, viaRoles = observed.ViaRoles, directState = observed.DirectState,
            previous, transactionRolledBack = rolledBack, coverage = "KnownTarget"
        });
}
