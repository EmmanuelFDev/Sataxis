using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using System.Data.Odbc;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;

namespace SATAxis.Infrastructure.Services;

/// <summary>
/// Clasifica errores de ejecución sin depender del handler concreto. Los errores
/// determinísticos (permisos, esquema, claves e integridad) no se reintentan;
/// deadlocks, timeout y fallas de transporte son transitorios. La cola decide el reintento según su presupuesto.
/// </summary>
public sealed partial class ExecutionFailureClassifier : IExecutionFailureClassifier
{
    private static readonly HashSet<int> TransientSqlNumbers = new()
    {
        -2, 20, 53, 64, 233, 1205, 40613, 40197, 40501, 10928, 10929,
        49918, 49919, 49920, 10053, 10054, 10060, 10061
    };

    public ExecutionFailureDescriptor Classify(
        Exception exception
    )
    {
        var descriptor = ClassifyCore(exception);
        var externalError = ExternalOperationErrorDiagnostics.TryGetCaptured(exception);
        return externalError is null ? descriptor : descriptor with
        {
            Summary = CleanMessage(externalError.Causes.FirstOrDefault()?.Message),
            UserAction = "Consulte el detalle técnico del error externo y revise la operación y el sistema de destino antes de volver a ejecutarla.",
            TechnicalDetails = JsonSerializer.Serialize(externalError, new JsonSerializerOptions(JsonSerializerDefaults.Web))
        };
    }

    private ExecutionFailureDescriptor ClassifyCore(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var known = FindKnownExecutionException(exception);
        if (known is not null)
        {
            return new ExecutionFailureDescriptor(
                known.ErrorCode,
                CleanMessage(known.Message),
                known.Retryable,
                known.UserAction,
                string.IsNullOrWhiteSpace(known.TechnicalDetails)
                    ? BuildTechnicalDetails(exception)
                    : CleanTechnicalDetails(known.TechnicalDetails),
                known.ResultJson);
        }

        var reservation = Enumerate(exception).OfType<RegistrationReservationException>().FirstOrDefault();
        if (reservation is not null)
        {
            // Una reserva temporal no demuestra que toda la operación sea segura para repetirse.
            return Descriptor(
                reservation.SqlReturnCode switch
                {
                    -1 => "REGISTRATION_RESERVATION_TIMEOUT",
                    -2 => "REGISTRATION_RESERVATION_CANCELLED",
                    -3 => "REGISTRATION_RESERVATION_DEADLOCK",
                    _ => "REGISTRATION_RESERVATION_FAILED"
                },
                reservation.Message,
                reservation.BeforeBusiness && reservation.CanRetry,
                reservation.BeforeBusiness && reservation.CanRetry
                    ? "La operación todavía no comenzó. Consulte el estado de la cola para saber si se programó otro intento de reserva."
                    : "Revise la fase, los efectos y el estado actual de la tarea antes de reintentar manualmente. La reserva no confirma que sea seguro repetir toda la operación.",
                exception);
        }

        var sql = FindSqlException(exception);
        if (sql is not null)
        {
            return ClassifySql(sql, exception);
        }

        if (Enumerate(exception).OfType<OdbcException>().FirstOrDefault() is { } odbc)
        {
            var states = odbc.Errors.Cast<OdbcError>().Select(item => item.SQLState).ToHashSet(StringComparer.Ordinal);
            var (code, summary) = states.Overlaps(["IM002", "IM003", "IM014"])
                ? ("ODBC_DRIVER_OR_DSN", "El controlador o DSN ODBC no está disponible para este proceso.")
                : states.Contains("28000")
                    ? ("ODBC_AUTHENTICATION_FAILED", "El origen ODBC rechazó la autenticación.")
                    : states.Overlaps(["HYT00", "HYT01", "S1T00"])
                        ? ("ODBC_TIMEOUT", "La operación ODBC agotó el tiempo de espera.")
                        : states.Any(state => state?.StartsWith("08", StringComparison.Ordinal) == true)
                            ? ("ODBC_CONNECTION_FAILED", "Se interrumpió o no se pudo abrir la conexión ODBC.")
                            : ("ODBC_ERROR", "La operación ODBC devolvió un error.");
            return Descriptor(code, summary, false,
                "Revise el diagnóstico del Conector y el efecto externo antes de reintentar.", exception);
        }

        var root = GetRootCause(exception);
        if (root is TimeoutException)
        {
            return Descriptor(
                "SQL_TIMEOUT",
                root.Message,
                true,
                "Consulte los intentos disponibles. Si se repite, revise la conectividad, los bloqueos y los tiempos de espera de SQL Server.",
                exception);
        }

        if (FindDbUpdateConcurrencyException(exception) is not null)
        {
            var failure = Descriptor(
                "DATABASE_CONCURRENCY_CONFLICT",
                "La persistencia interna cambió durante la operación. No se reintentará sin conocer si ya hubo un efecto externo.",
                false,
                "Revise la fase y el estado recargado del diagnóstico antes de reenviar el trabajo.",
                exception);
            if (!PersistenceConcurrencyDiagnostic.TryRead(exception, out var concurrency)) return failure;
            return failure with
            {
                Summary = concurrency.ExternalMutationStarted == false
                    ? "La persistencia interna cambió antes de iniciar cambios en la plataforma. Revise el diagnóstico antes de reintentar."
                    : failure.Summary,
                ResultJson = JsonSecretRegex().Replace(JsonSerializer.Serialize(new { phase = concurrency.Phase,
                    externalMutationStarted = concurrency.ExternalMutationStarted, persistence = concurrency },
                    new JsonSerializerOptions(JsonSerializerDefaults.Web)), "$1\"[REDACTED]\"")
            };
        }

        if (exception is DbUpdateException)
        {
            return Descriptor(
                "DATABASE_WRITE_REJECTED",
                root.Message,
                false,
                "Revise el detalle técnico y corrija el dato o la restricción indicada antes de reenviar el trabajo.",
                exception);
        }

        return Descriptor(
            "UNEXPECTED_EXECUTION_ERROR",
            root.Message,
            false,
            "Revise y corrija el diagnóstico antes de reenviar el trabajo. SATAxis solo reintenta fallas reconocidas como transitorias.",
            exception);
    }

    private static ExecutionFailureDescriptor ClassifySql(
        SqlException sql,
        Exception original
    )
    {
        var number = sql.Errors.Cast<SqlError>().Select(error => error.Number).FirstOrDefault();
        var message = CleanMessage(GetRootCause(original).Message);

        if (sql.Errors.Cast<SqlError>().Any(error => error.Number == 229)
            || message.Contains("permission denied", StringComparison.OrdinalIgnoreCase)
            || message.Contains("permiso denegado", StringComparison.OrdinalIgnoreCase))
        {
            return Descriptor(
                "SQL_PERMISSION_DENIED",
                message,
                false,
                "Ejecute la actualización de SATAxis con una cuenta instaladora con permisos DDL. No otorgue CREATE TABLE al usuario runtime.",
                original);
        }

        if (sql.Errors.Cast<SqlError>().Any(error => error.Number is 207 or 208 or 2812))
        {
            return Descriptor(
                "SQL_SCHEMA_NOT_READY",
                message,
                false,
                "Ejecute nuevamente el instalador de SATAxis en modo Conservar base para reparar el esquema antes de reenviar el trabajo.",
                original);
        }

        if (sql.Errors.Cast<SqlError>().Any(error => error.Number is 18456 or 4060 or 916))
        {
            return Descriptor(
                "SQL_RUNTIME_LOGIN_INVALID",
                message,
                false,
                "Abra el administrador de cuentas de proceso, valide o rote la credencial SQL runtime y reinicie API/Worker.",
                original);
        }

        if (sql.Errors.Cast<SqlError>().Any(error => error.Number is 2601 or 2627))
        {
            return Descriptor(
                "SQL_DUPLICATE_KEY",
                message,
                false,
                "Revise la clave duplicada informada. SATAxis evita duplicados del escenario de prueba; si persiste, retire el manifiesto interrumpido y vuelva a cargar.",
                original);
        }

        if (sql.Errors.Cast<SqlError>().Any(error => error.Number == 547))
        {
            return Descriptor(
                "SQL_INTEGRITY_CONSTRAINT",
                message,
                false,
                "Corrija la relación o restricción indicada antes de reenviar la operación.",
                original);
        }

        if (sql.Errors.Cast<SqlError>().Any(error => TransientSqlNumbers.Contains(error.Number)))
        {
            return Descriptor(
                $"SQL_TRANSIENT_{number}",
                message,
                true,
                "Consulte el estado de la ejecución y sus intentos disponibles. Si el error persiste, revise la disponibilidad, la red, los bloqueos y la carga de SQL Server.",
                original);
        }

        return Descriptor(
            number == 0 ? "SQL_EXECUTION_FAILED" : $"SQL_{number}",
            message,
            false,
            "Revise el error SQL antes de reenviar el trabajo. Los errores SQL no clasificados no se reintentan para evitar ciclos inútiles.",
            original);
    }

    private static ExecutionFailureDescriptor Descriptor(
        string code,
        string summary,
        bool isRetryable,
        string action,
        Exception original
    )
    {
        return new(code, CleanMessage(summary), isRetryable, action, BuildTechnicalDetails(original));
    }

    private static SataxisExecutionException? FindKnownExecutionException(
        Exception exception
    )
    {
        foreach (var current in Enumerate(exception))
        {
            if (current is SataxisExecutionException known)
            {
                return known;
            }
        }
        return null;
    }

    private static DbUpdateConcurrencyException? FindDbUpdateConcurrencyException(
        Exception exception
    )
    {
        foreach (var current in Enumerate(exception))
        {
            if (current is DbUpdateConcurrencyException concurrency)
            {
                return concurrency;
            }
        }
        return null;
    }

    private static SqlException? FindSqlException(
        Exception exception
    )
    {
        foreach (var current in Enumerate(exception))
        {
            if (current is SqlException sql)
            {
                return sql;
            }
        }
        return null;
    }

    private static Exception GetRootCause(
        Exception exception
    )
    {
        return Enumerate(exception).LastOrDefault(current => !string.IsNullOrWhiteSpace(current.Message)) ?? exception;
    }

    private static IEnumerable<Exception> Enumerate(
        Exception exception
    )
    {
        var visited = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<Exception>();
        queue.Enqueue(exception);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!visited.Add(current))
            {
                continue;
            }
            yield return current;

            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.Flatten().InnerExceptions)
                {
                    queue.Enqueue(inner);
                }
            }
            else if (current.InnerException is not null)
            {
                queue.Enqueue(current.InnerException);
            }
        }
    }

    private static string BuildTechnicalDetails(
        Exception exception
    )
    {
        var builder = new StringBuilder();
        var index = 0;
        foreach (var current in Enumerate(exception))
        {
            if (index++ > 0)
            {
                builder.AppendLine("--- inner exception ---");
            }
            builder.Append(current.GetType().FullName).Append(": ").AppendLine(CleanMessage(current.Message));
            if (current is RegistrationReservationException reservation)
            {
                builder.Append("Reserva de registro: resultado SQL ").Append(reservation.SqlReturnCode)
                    .Append("; recurso: ").Append(CleanMessage(reservation.Resource))
                    .Append("; intentos: ").Append(reservation.Attempts)
                    .Append("; espera: ").Append(reservation.WaitedMilliseconds).AppendLine(" ms.");
            }
            if (current is SqlException sql)
            {
                foreach (SqlError error in sql.Errors)
                {
                    builder.Append("SQL ").Append(error.Number).Append(" / state ").Append(error.State)
                        .Append(" / class ").Append(error.Class).Append(": ").AppendLine(CleanMessage(error.Message));
                }
            }
        }

        if (PersistenceConcurrencyDiagnostic.TryRead(exception, out var concurrency))
        {
            builder.Append("Fase: ").AppendLine(CleanMessage(concurrency.Phase));
            builder.AppendLine("Concurrencia de persistencia:");
            builder.AppendLine(CleanTechnicalDetails(JsonSerializer.Serialize(concurrency, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        }
        var value = builder.ToString().Trim();
        return value.Length <= 6000 ? value : value[..6000] + "\n… detalle truncado …";
    }

    private static string CleanMessage(
        string? value
    )
    {
        var clean = RedactSecrets(
            string.IsNullOrWhiteSpace(value) ? "Error técnico sin mensaje adicional." : value.Trim());
        clean = clean.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
        while (clean.Contains("  ", StringComparison.Ordinal))
        {
            clean = clean.Replace("  ", " ", StringComparison.Ordinal);
        }
        return clean.Length <= 1200 ? clean : clean[..1200] + "…";
    }

    private static string CleanTechnicalDetails(
        string? value
    )
    {
        var clean = RedactSecrets(
            string.IsNullOrWhiteSpace(value) ? "Error técnico sin detalle adicional." : value.Trim());
        return clean.Length <= 6000 ? clean : clean[..6000] + "\n… detalle truncado …";
    }

    private static string RedactSecrets(
        string value
    )
    {
        var clean = value;
        clean = BearerTokenRegex().Replace(clean, "Bearer [REDACTED]");
        clean = JwtRegex().Replace(clean, "[REDACTED]");
        clean = ConnectionStringPasswordRegex().Replace(clean, match => $"{match.Groups[1].Value}[REDACTED]");
        clean = JsonSecretRegex().Replace(clean, match => $"{match.Groups[1].Value}\"[REDACTED]\"");
        clean = KeyValueSecretRegex().Replace(clean, match => $"{match.Groups[1].Value}[REDACTED]");
        return clean;
    }

    internal static string SanitizeMessage(
        string? value
    )
    {
        return CleanMessage(value);
    }

    [GeneratedRegex(@"(?i)\bBearer\s+[A-Za-z0-9\-._~+/]+=*", RegexOptions.CultureInvariant)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"(?i)(\b(?:Password|Pwd)\s*=\s*)[^;\r\n]+", RegexOptions.CultureInvariant)]
    private static partial Regex ConnectionStringPasswordRegex();

    [GeneratedRegex("(?i)(\"(?:password|passwd|pwd|secret|clientSecret|client_secret|token|accessToken|access_token|refreshToken|refresh_token|authorization|apiKey|api_key|connectionString|connection_string|bindPassword|smtpPassword|workerPassword|seedPassword|jwtSecret)\"\\s*:\\s*)\"(?:\\\\.|[^\"])*\"", RegexOptions.CultureInvariant)]
    private static partial Regex JsonSecretRegex();

    [GeneratedRegex(@"(?i)(\b(?:password|passwd|pwd|secret|clientSecret|client_secret|token|accessToken|access_token|refreshToken|refresh_token|authorization|apiKey|api_key|connectionString|connection_string|bindPassword|smtpPassword|workerPassword|seedPassword|jwtSecret)\s*[=:]\s*)[^\s,;|&]+", RegexOptions.CultureInvariant)]
    private static partial Regex KeyValueSecretRegex();
}
