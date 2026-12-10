using System.Diagnostics;
using SATAxis.Api.Security;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auditing;

namespace SATAxis.Api.Middleware;

public sealed class RequestAuditMiddleware
{
    private static readonly object FailedRequestCompletion = new();
    private readonly RequestDelegate _next;
    private readonly ILogger<RequestAuditMiddleware> _logger;

    public RequestAuditMiddleware(
        RequestDelegate next,
        ILogger<RequestAuditMiddleware> logger
    )
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(
        HttpContext context
    )
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await _next(context);
        }
        catch
        {
            stopwatch.Stop();
            // El manejador exterior aún debe clasificar la excepción: no inventar un HTTP 500.
            context.Items[FailedRequestCompletion] = (Func<int, Task>)(status => AuditIfRequiredAsync(context, status, stopwatch.ElapsedMilliseconds));
            throw;
        }
        stopwatch.Stop();
        await AuditIfRequiredAsync(context, context.Response.StatusCode, stopwatch.ElapsedMilliseconds);
    }

    internal static Task CompleteFailedRequestAsync(HttpContext context, int statusCode)
    {
        if (!context.Items.Remove(FailedRequestCompletion, out var value) || value is not Func<int, Task> complete)
            return Task.CompletedTask;
        return complete(statusCode);
    }

    private Task AuditIfRequiredAsync(HttpContext context, int statusCode, long durationMs)
        => !context.RequestAborted.IsCancellationRequested
            && RequestAuditPolicy.ShouldAudit(context.Request.Method, context.Request.Path.Value ?? string.Empty, statusCode)
            ? RecordAsync(context, statusCode, durationMs) : Task.CompletedTask;

    private async Task RecordAsync(HttpContext context, int statusCode, long durationMs)
    {
        try
        {
            var audit = context.RequestServices.GetRequiredService<IAuditWriter>();
            var path = context.Request.Path.Value ?? string.Empty;
            var action = AuditHttpRequestClassifier.ResolveAction(
                context.Request.Method,
                path
            );
            var category = AuditHttpRequestClassifier.ResolveCategory(
                path,
                action
            );
            var targetEntityType = AuditHttpRequestClassifier.ResolveTargetEntityType(
                path,
                action
            );
            var module = AuditHttpRequestClassifier.ResolveModule(
                path,
                action
            );
            var result = statusCode >= 400 ? "Failed" : "Success";
            var message = BuildMessage(
                context,
                statusCode,
                durationMs
            );
            await audit.WriteAsync(
                action,
                targetEntityType,
                null,
                newValues: new
                {
                    Metodo = context.Request.Method,
                    Ruta = context.Request.Path.Value,
                    EstadoHttp = statusCode,
                    DuracionMs = durationMs,
                    Parametros = SensitiveDataRedactor.SafeQueryKeySummary(context.Request.Query)
                },
                result: result,
                justification: $"HTTP {statusCode} en {durationMs} ms",
                cancellationToken: context.RequestAborted,
                module: module,
                category: category,
                eventType: category == "CargaInformacion" ? "DataLoad" : "Request",
                message: message);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "No se pudo registrar auditoria HTTP SATAxis.");
        }
    }

    private static string BuildMessage(
        HttpContext context,
        int statusCode,
        long durationMs
    )
    {
        var method = context.Request.Method.ToUpperInvariant();
        var path = context.Request.Path.Value ?? string.Empty;
        var queryKeys = SensitiveDataRedactor.SafeQueryKeySummary(context.Request.Query);
        var querySuffix = string.IsNullOrWhiteSpace(queryKeys) ? string.Empty : $" · parámetros: {queryKeys}";
        return $"{method} {path}{querySuffix} · HTTP {statusCode} · {durationMs} ms";
    }
}
