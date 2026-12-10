using System.ComponentModel;
using System.Diagnostics;
using System.DirectoryServices.Protocols;
using System.Globalization;
using System.Net.Mail;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using System.Data.Odbc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Diagnostics;
using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

/// <summary>Conserva la evidencia original antes de que un adaptador traduzca o descarte el error.</summary>
public sealed class ExternalOperationErrorDiagnostics(
    IServiceScopeFactory scopes,
    ICurrentSysUserService currentUser,
    IConfiguration configuration,
    ILogger<ExternalOperationErrorDiagnostics> logger) : IExternalOperationErrorDiagnostics
{
    private const string AttachedDiagnostic = "SATAxis.ExternalOperationError";
    private readonly AsyncLocal<ExternalOperationErrorContext?> _operationContext = new();

    public IDisposable UseContext(ExternalOperationErrorContext context)
    {
        var previous = _operationContext.Value;
        _operationContext.Value = MergeContext(context, previous);
        return new OperationContextScope(() => _operationContext.Value = previous);
    }

    private static ExternalOperationErrorContext MergeContext(ExternalOperationErrorContext context,
        ExternalOperationErrorContext? parent) => parent is null ? context : context with
    {
        Target = string.IsNullOrWhiteSpace(context.Target) ? parent.Target : context.Target,
        ConnectorId = context.ConnectorId ?? parent.ConnectorId,
        TaskId = context.TaskId ?? parent.TaskId,
        RunId = context.RunId ?? parent.RunId,
        JobId = context.JobId ?? parent.JobId,
        CorrelationId = string.IsNullOrWhiteSpace(context.CorrelationId) ? parent.CorrelationId : context.CorrelationId,
        Phase = context.Phase == "No determinada" ? parent.Phase : context.Phase,
        TransactionRolledBack = context.TransactionRolledBack ?? parent.TransactionRolledBack
    };

    private sealed class OperationContextScope(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    public static ExternalOperationErrorDiagnostic? TryGetCaptured(Exception error)
    {
        if (error.Data[AttachedDiagnostic] is ExternalOperationErrorDiagnostic diagnostic) return diagnostic;
        if (error is AggregateException aggregate)
            return aggregate.InnerExceptions.Select(TryGetCaptured).FirstOrDefault(value => value is not null);
        return error.InnerException is null ? null : TryGetCaptured(error.InnerException);
    }

    public async Task<T> RunAsync<T>(ExternalOperationErrorContext context, Func<Task<T>> operation,
        IEnumerable<string>? secrets = null, CancellationToken cancellationToken = default)
    {
        try { return await operation(); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            await CaptureAsync(error, context, secrets);
            throw;
        }
    }

    public async Task RunAsync(ExternalOperationErrorContext context, Func<Task> operation,
        IEnumerable<string>? secrets = null, CancellationToken cancellationToken = default)
        => await RunAsync(context, async () => { await operation(); return true; }, secrets, cancellationToken);

    public async Task<ExternalOperationErrorDiagnostic> CaptureAsync(Exception error,
        ExternalOperationErrorContext context, IEnumerable<string>? secrets = null)
    {
        // El mismo error puede atravesar lector, captura y API. Conservamos un solo origen.
        if (error.Data[AttachedDiagnostic] is ExternalOperationErrorDiagnostic previous) return previous;
        context = MergeContext(context, _operationContext.Value);
        var diagnostic = await EnrichAsync(Build(error, context, string.IsNullOrWhiteSpace(context.CorrelationId) ? Correlation() : context.CorrelationId, secrets));
        error.Data[AttachedDiagnostic] = diagnostic;
        await PersistAsync(diagnostic);
        return diagnostic;
    }

    public async Task<ExternalOperationErrorDiagnostic> CaptureResultAsync(ExternalOperationErrorContext context,
        string message, string standardError = "", string standardOutput = "", int? exitCode = null,
        bool timedOut = false, IEnumerable<string>? secrets = null)
    {
        context = MergeContext(context, _operationContext.Value);
        var diagnostic = new ExternalOperationErrorDiagnostic(Guid.NewGuid(), DateTimeOffset.UtcNow,
            string.IsNullOrWhiteSpace(context.CorrelationId) ? Correlation() : context.CorrelationId, context,
            [new("Resultado externo fallido", ExternalOperationErrorRedactor.Redact(message, secrets),
                exitCode?.ToString(CultureInfo.InvariantCulture) ?? string.Empty)], string.Empty,
            ExternalOperationErrorRedactor.Redact(standardError, secrets),
            ExternalOperationErrorRedactor.Redact(standardOutput, secrets), exitCode, timedOut);
        diagnostic = await EnrichAsync(diagnostic);
        await PersistAsync(diagnostic);
        return diagnostic;
    }

    internal static ExternalOperationErrorDiagnostic Build(Exception error, ExternalOperationErrorContext context,
        string correlationId, IEnumerable<string>? secrets = null)
    {
        var secretValues = secrets?.ToArray() ?? [];
        var causes = new List<ExternalOperationErrorCause>();
        var additionalTraces = new List<string>();
        var visited = new HashSet<Exception>(ReferenceEqualityComparer.Instance);
        void Visit(Exception current)
        {
            if (!visited.Add(current)) return;
            string Clean(string value) => ExternalOperationErrorRedactor.Redact(value, secretValues);
            if (current is SapOperationException sap)
            {
                context = context with { Operation = sap.Diagnostic.Operation, Phase = sap.Diagnostic.Phase,
                    RfcName = sap.Diagnostic.RfcName, TableName = sap.Diagnostic.TableName };
                causes.Add(new(sap.Diagnostic.TechnicalErrorType, Clean(sap.Diagnostic.Message), Clean(sap.Diagnostic.NativeCode)));
            }
            else causes.Add(new(current.GetType().FullName ?? current.GetType().Name, Clean(current.Message), NativeCode(current)));
            if (current.Data["SATAxis.ExternalResponseBody"] is string responseBody)
                causes.Add(new("Respuesta externa original", Clean(responseBody), string.Empty));
            if (current is SqlException sql)
                foreach (SqlError item in sql.Errors)
                    causes.Add(new("SQL Server", Clean(item.Message), item.Number.ToString(CultureInfo.InvariantCulture),
                        item.State.ToString(CultureInfo.InvariantCulture), item.Class.ToString(CultureInfo.InvariantCulture)));
            if (current is OdbcException odbc)
                foreach (OdbcError item in odbc.Errors)
                    causes.Add(new("ODBC", Clean(item.Message), item.NativeError.ToString(CultureInfo.InvariantCulture),
                        Clean(item.SQLState)));
            if (current is LdapException ldap && !string.IsNullOrEmpty(ldap.ServerErrorMessage))
                causes.Add(new("Respuesta LDAP", Clean(ldap.ServerErrorMessage), ldap.ErrorCode.ToString(CultureInfo.InvariantCulture)));
            if (current is DirectoryOperationException directory && directory.Response is { } response)
                causes.Add(new("Respuesta del directorio", Clean(response.ErrorMessage ?? string.Empty),
                    ((int)response.ResultCode).ToString(CultureInfo.InvariantCulture), response.ResultCode.ToString()));
            if (current is AggregateException aggregate)
                foreach (var inner in aggregate.InnerExceptions) Visit(inner);
            else if (current.InnerException is { } inner) Visit(inner);
            if (current.Data["SATAxis.ExternalRollbackError"] is Exception rollbackError && !visited.Contains(rollbackError))
            {
                additionalTraces.Add(rollbackError.ToString());
                Visit(rollbackError);
            }
        }
        Visit(error);
        return new(Guid.NewGuid(), DateTimeOffset.UtcNow, correlationId, context, causes,
            ExternalOperationErrorRedactor.Redact(string.Join("\n--- Error adicional de reversión ---\n",
                new[] { error.ToString() }.Concat(additionalTraces)), secretValues));
    }

    private static string NativeCode(Exception error) => error switch
    {
        SqlException sql => sql.Number.ToString(CultureInfo.InvariantCulture),
        LdapException ldap => ldap.ErrorCode.ToString(CultureInfo.InvariantCulture),
        DirectoryOperationException directory when directory.Response is { } response => ((int)response.ResultCode).ToString(CultureInfo.InvariantCulture),
        SmtpException smtp => ((int)smtp.StatusCode).ToString(CultureInfo.InvariantCulture),
        HttpRequestException http when http.StatusCode.HasValue => ((int)http.StatusCode.Value).ToString(CultureInfo.InvariantCulture),
        Win32Exception windows => windows.NativeErrorCode.ToString(CultureInfo.InvariantCulture),
        _ => $"HRESULT 0x{error.HResult:X8}"
    };

    private string Correlation() => string.IsNullOrWhiteSpace(currentUser.CorrelationId)
        ? Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N") : currentUser.CorrelationId;

    private async Task<ExternalOperationErrorDiagnostic> EnrichAsync(ExternalOperationErrorDiagnostic diagnostic)
    {
        if (!diagnostic.Context.TaskId.HasValue || diagnostic.Context.JobId.HasValue) return diagnostic;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SataxisDbContext>();
            var job = await (from queue in db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                join task in db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters() on queue.EntityId equals (long?)task.Id
                where !queue.IsDeleted && !task.IsDeleted && task.PublicId == diagnostic.Context.TaskId
                    && queue.EntityType == nameof(AccessRemediationTask) && queue.Status == ExecutionQueueStatuses.Running
                orderby queue.Id descending
                select new { queue.PublicId, queue.CorrelationId }).FirstOrDefaultAsync(timeout.Token);
            if (job is not null)
                return diagnostic with { CorrelationId = job.CorrelationId,
                    Context = diagnostic.Context with { JobId = job.PublicId, CorrelationId = job.CorrelationId } };
        }
        catch
        {
            // Fallar al obtener metadatos no borra la evidencia original; PersistAsync conserva archivo y fallback.
        }
        return diagnostic;
    }

    private async Task PersistAsync(ExternalOperationErrorDiagnostic diagnostic)
    {
        var json = JsonSerializer.Serialize(diagnostic, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        // El archivo conserva también errores de autenticación y fallos de la propia persistencia.
        // No se serializan requests, credenciales ni objetos Exception sin sanitizar.
        try
        {
            var root = configuration["SATAxis:Logging:ExternalErrorsDirectory"];
            if (string.IsNullOrWhiteSpace(root))
            {
                var logPath = configuration["SATAxis:Logging:ApiLogPath"];
                root = string.IsNullOrWhiteSpace(logPath) ? Path.Combine(AppContext.BaseDirectory, "logs") : Path.GetDirectoryName(Path.GetFullPath(logPath));
            }
            Directory.CreateDirectory(root!);
            await File.AppendAllTextAsync(Path.Combine(root!, $"sataxis-external-errors-{diagnostic.OccurredAt:yyyyMMdd}.jsonl"), json + Environment.NewLine);
        }
        catch (Exception persistenceError)
        {
            logger.LogError("No se pudo guardar el archivo de diagnóstico externo {Id}: {Error}. Evidencia: {Diagnostic}",
                diagnostic.Id, ExternalOperationErrorRedactor.Redact(persistenceError.Message), json);
        }
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SataxisDbContext>();
            var log = new AuditLog
            {
                Timestamp = diagnostic.OccurredAt, CorrelationId = diagnostic.CorrelationId,
                Action = "ExternalOperationFailed", TargetEntityType = diagnostic.Context.ConnectorId.HasValue ? nameof(Connector) : diagnostic.Context.Provider,
                TargetEntityPublicId = diagnostic.Context.ConnectorId,
                SysUserPublicId = currentUser.SysUserPublicId, Username = currentUser.Username, RoleSnapshot = string.Join(',', currentUser.Roles),
                IpAddress = currentUser.IpAddress, UserAgent = currentUser.UserAgent,
                RequestPath = currentUser.RequestPath, HttpMethod = currentUser.HttpMethod,
                NewValuesJson = json, Result = "Failed", Module = "EXT", Category = "Error", Severity = "E", EventType = "Error",
                EventCode = "EXT-EXTERNAL-ERROR", ErrorCode = diagnostic.Causes.FirstOrDefault(cause => cause.NativeCode.Length > 0 && !cause.NativeCode.StartsWith("HRESULT", StringComparison.Ordinal))?.NativeCode
                    ?? diagnostic.Causes.FirstOrDefault()?.NativeCode ?? string.Empty,
                Source = "SATAxis.ExternalOperations",
                Message = $"Falló la operación externa {diagnostic.Context.Operation} ({diagnostic.Context.Provider})."
            };
            db.AuditLogs.Add(log);
            if (diagnostic.Context.JobId.HasValue)
            {
                var jobId = await db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                    .Where(job => job.PublicId == diagnostic.Context.JobId && !job.IsDeleted)
                    .Select(job => (long?)job.Id).FirstOrDefaultAsync(timeout.Token);
                if (jobId.HasValue)
                    db.ExecutionQueueItemLogs.Add(new ExecutionQueueItemLog
                    {
                        ExecutionQueueItemId = jobId.Value, Timestamp = diagnostic.OccurredAt, Level = "Error",
                        Message = log.Message,
                        DetailsJson = JsonSerializer.Serialize(new { resumen = log.Message,
                            tecnico = new { proveedor = diagnostic.Context.Provider, operacion = diagnostic.Context.Operation,
                                codigoExterno = log.ErrorCode, diagnosticoId = diagnostic.Id, correlacion = diagnostic.CorrelationId },
                            diagnostico = json })
                    });
            }
            await db.SaveChangesAsync(timeout.Token);
        }
        catch (Exception persistenceError)
        {
            logger.LogError("No se pudo guardar la auditoría del error externo {Id}: {Error}. Evidencia: {Diagnostic}",
                diagnostic.Id, ExternalOperationErrorRedactor.Redact(persistenceError.Message), json);
        }
    }
}
