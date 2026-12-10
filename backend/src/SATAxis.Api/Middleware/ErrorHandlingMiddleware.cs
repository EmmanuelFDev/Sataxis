using Microsoft.Extensions.DependencyInjection;
using System.Data.Common;
using System.Net;
using System.Text.Json;
using SATAxis.Api.Diagnostics;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.Common;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Api.Middleware;

public sealed class ErrorHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ErrorHandlingMiddleware> _logger;
    private readonly IHostEnvironment _environment;
    private readonly IConfiguration _configuration;

    public ErrorHandlingMiddleware(
        RequestDelegate next,
        ILogger<ErrorHandlingMiddleware> logger,
        IHostEnvironment environment,
        IConfiguration configuration
    )
    {
        _next = next;
        _logger = logger;
        _environment = environment;
        _configuration = configuration;
    }

    public async Task InvokeAsync(
        HttpContext context
    )
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex) when (context.RequestAborted.IsCancellationRequested
            && ex is OperationCanceledException or DbException or IOException)
        {
            var query = context.Features.Get<QueryCancellationRequest>();
            var status = query?.TimedOut == true ? StatusCodes.Status504GatewayTimeout : StatusCodes.Status499ClientClosedRequest;
            await RequestAuditMiddleware.CompleteFailedRequestAsync(context, status);
            if (context.Response.HasStarted) { context.Abort(); return; }
            context.Response.StatusCode = status;
            if (query?.TimedOut == true)
            {
                _logger.LogInformation("La consulta superó su plazo y fue cancelada. Ruta: {Path}. Correlación: {TraceId}",
                    context.Request.Path, context.TraceIdentifier);
                await context.Response.WriteAsJsonAsync(new
                {
                    code = "query_timeout",
                    message = "La consulta superó el tiempo disponible y fue cancelada. Puede volver a intentarla."
                }, cancellationToken: query.ConnectionAborted);
            }
        }
        catch (DownloadAuthorizationLostException ex)
        {
            if (!context.Response.HasStarted)
            {
                context.Response.Clear();
                context.Response.Headers.CacheControl = "no-store";
                await HandleAsync(context, ex, HttpStatusCode.Forbidden);
                return;
            }

            await RequestAuditMiddleware.CompleteFailedRequestAsync(context, StatusCodes.Status403Forbidden);
            _logger.LogInformation("Descarga interrumpida por revocación de acceso. Correlación: {TraceId}.", context.TraceIdentifier);
            context.Abort();
        }
        catch (UnauthorizedAccessException ex)
        {
            await HandleAsync(context, ex, HttpStatusCode.Forbidden);
        }
        catch (DynamicEntityQueryException ex)
        {
            await HandleAsync(context, ex, (HttpStatusCode)ex.StatusCode);
        }
        catch (ArgumentException ex)
        {
            await HandleAsync(context, ex, HttpStatusCode.BadRequest);
        }
        catch (InvalidOperationException ex)
        {
            await HandleAsync(context, ex, HttpStatusCode.BadRequest);
        }
        catch (Exception ex)
        {
            await HandleAsync(context, ex, HttpStatusCode.InternalServerError);
        }
    }

    private async Task HandleAsync(
        HttpContext context,
        Exception ex,
        HttpStatusCode defaultStatusCode
    )
    {
        if (context.Response.HasStarted)
        {
            await RequestAuditMiddleware.CompleteFailedRequestAsync(context, context.Response.StatusCode);
            _logger.LogError("La respuesta SATAxis ya comenzó. Correlación: {TraceId}. Detalle: {Detail}", context.TraceIdentifier,
                ExternalOperationErrorDiagnostics.TryGetCaptured(ex)?.Trace ?? SensitiveDataRedactor.Redact(ex.ToString()));
            throw ex;
        }

        var info = SataxisErrorCatalog.Resolve(context, ex, defaultStatusCode);
        await RequestAuditMiddleware.CompleteFailedRequestAsync(context, (int)info.StatusCode);
        var safeDetail = ExternalOperationErrorDiagnostics.TryGetCaptured(ex)?.Trace
            ?? SensitiveDataRedactor.Redact(BuildDetail(ex));
        _logger.LogError(
            "Error SATAxis {ErrorCode} {Module} {Severity}. Correlación: {TraceId}. Detalle: {SafeDetail}",
            info.Code,
            info.Module,
            info.Severity,
            context.TraceIdentifier, safeDetail);

        TryWriteErrorLog(context, ex, info, safeDetail);
        await TryWriteAuditErrorAsync(context, info, ex, safeDetail);
        await WriteErrorAsync(context, info, safeDetail, ex as ResourceVersionConflictException);
    }

    private void TryWriteErrorLog(
        HttpContext context,
        Exception ex,
        SataxisErrorInfo info,
        string safeDetail
    )
    {
        string? root = null;
        try
        {
            var configuredLogPath = _configuration.GetValue<string>("SATAxis:Logging:ApiLogPath");
            root = string.IsNullOrWhiteSpace(configuredLogPath)
                ? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "logs"))
                : Path.GetDirectoryName(Path.GetFullPath(configuredLogPath));
            if (string.IsNullOrWhiteSpace(root))
            {
                return;
            }
            Directory.CreateDirectory(root);
            var file = Path.Combine(root, $"sataxis-api-errors-{DateTimeOffset.UtcNow:yyyyMMdd}.log");
            var safeStack = ExternalOperationErrorDiagnostics.TryGetCaptured(ex)?.Trace ?? SensitiveDataRedactor.Redact(ex.ToString());
            var line = $"[{DateTimeOffset.UtcNow:O}] Code={info.Code} | Severity={info.Severity} | Module={info.Module} | TraceId={context.TraceIdentifier} | Method={context.Request.Method} | Path={context.Request.Path} | Title={info.LogTitle} | Detail={safeDetail}{Environment.NewLine}{safeStack}{Environment.NewLine}";
            File.AppendAllText(file, line);
        }
        catch (Exception logException)
        {
            _logger.LogCritical(logException,
                "No se pudo escribir el diagnóstico de la API en {LogDirectory}. TraceId: {TraceId}",
                root ?? "(sin directorio)",
                context.TraceIdentifier);
        }
    }

    private static async Task TryWriteAuditErrorAsync(
        HttpContext context,
        SataxisErrorInfo info,
        Exception exception,
        string safeDetail
    )
    {
        try
        {
            // El DbContext del request puede haber quedado en estado inválido después
            // de una excepción de persistencia. La auditoría del error se escribe en
            // un scope independiente para no volver a ejecutar DetectChanges sobre el
            // mismo ChangeTracker dañado y conservar siempre la correlación de soporte.
            using var auditScope = context.RequestServices
                .GetRequiredService<IServiceScopeFactory>()
                .CreateScope();
            var audit = auditScope.ServiceProvider.GetService<IAuditWriter>();
            if (audit is null)
            {
                return;
            }
            await audit.WriteAsync(
                "UnhandledError",
                "ApiRequest",
                null,
                newValues: new
                {
                    context.Request.Method,
                    Path = context.Request.Path.Value,
                    ExceptionType = exception.GetType().Name,
                    Detail = safeDetail,
                    Reservation = exception is RegistrationReservationException reservation
                        ? new { reservation.SqlReturnCode, reservation.Resource, reservation.Attempts, reservation.WaitedMilliseconds }
                        : null
                },
                result: "Failed",
                justification: $"Error {info.Code}; correlación {context.TraceIdentifier}",
                cancellationToken: context.RequestAborted,
                module: info.Module,
                category: "Error",
                severity: info.Severity,
                eventType: "Error",
                message: info.LogTitle,
                errorCode: info.Code,
                source: "SATAxis.Api.ErrorHandling");
        }
        catch
        {
            // El registro de auditoría no puede romper el manejo del error.
        }
    }

    private static string BuildDetail(
        Exception ex
    )
    {
        var messages = new List<string>();
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (!string.IsNullOrWhiteSpace(current.Message)
                && !messages.Contains(current.Message, StringComparer.Ordinal))
            {
                messages.Add(current.Message);
            }
        }
        return SensitiveDataRedactor.RedactText(string.Join(" | ", messages), 8_192);
    }

    private async Task WriteErrorAsync(
        HttpContext context,
        SataxisErrorInfo info,
        string safeDetail,
        ResourceVersionConflictException? conflict
    )
    {
        context.Response.Clear();
        context.Response.StatusCode = (int)info.StatusCode;
        context.Response.ContentType = "application/problem+json; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";
        if (info.RetryAfterSeconds is int retryAfter)
            context.Response.Headers["Retry-After"] = retryAfter.ToString(System.Globalization.CultureInfo.InvariantCulture);

        var exposeDetails = _environment.IsDevelopment()
                            && _configuration.GetValue("SATAxis:ExposeErrorDetails", false);
        var payload = JsonSerializer.Serialize(new
        {
            type = "about:blank",
            title = info.UserMessage,
            status = (int)info.StatusCode,
            error = info.UserMessage,
            errorCode = info.Code,
            conflictCause = info.ConflictCause,
            blockingOperation = await GovernedConflict.VisibleAsync(context, conflict),
            trackingCode = info.Code,
            module = info.Module,
            severity = info.Severity,
            field = info.Field,
            detail = exposeDetails ? safeDetail : null,
            technicalCorrelationId = context.TraceIdentifier,
            correlationId = context.TraceIdentifier
        });
        await context.Response.WriteAsync(payload, context.RequestAborted);
    }
}
