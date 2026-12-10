using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using SATAxis.Application.DynamicQueries;

namespace SATAxis.Api.Diagnostics;

[AttributeUsage(AttributeTargets.Method)]
public sealed class DynamicEntityQueryModelStateFilterAttribute : ActionFilterAttribute
{
    public DynamicEntityQueryModelStateFilterAttribute()
    {
        Order = -3000;
    }

    public override void OnActionExecuting(
        ActionExecutingContext context
    )
    {
        if (context.ModelState.IsValid)
        {
            return;
        }

        var error = context.ModelState
            .SelectMany(entry => entry.Value?.Errors.Select(modelError => (entry.Key, modelError))
                                 ?? Array.Empty<(string Key, Microsoft.AspNetCore.Mvc.ModelBinding.ModelError Error)>())
            .FirstOrDefault();
        var jsonException = FindJsonException(error.modelError?.Exception);
        var field = NormalizeField(jsonException?.Path ?? error.Key);
        var code = field?.EndsWith(".direction", StringComparison.OrdinalIgnoreCase) == true
            ? "ORDER_DIRECTION_INVALID"
            : field?.EndsWith(".operator", StringComparison.OrdinalIgnoreCase) == true
                ? "FILTER_OPERATOR_INVALID"
                : "INVALID_JSON";
        var message = code switch
        {
            "ORDER_DIRECTION_INVALID" => "La dirección de orden no es válida.",
            "FILTER_OPERATOR_INVALID" => "El operador de consulta no es válido.",
            _ => "El cuerpo JSON no es válido para la consulta dinámica."
        };
        var exception = DynamicEntityQueryException.BadRequest(code, message, field);
        var info = SataxisErrorCatalog.Resolve(context.HttpContext, exception, HttpStatusCode.BadRequest);
        var correlationId = context.HttpContext.TraceIdentifier;
        var result = new ObjectResult(new
        {
            type = "about:blank",
            title = info.UserMessage,
            status = StatusCodes.Status400BadRequest,
            error = info.UserMessage,
            errorCode = info.Code,
            trackingCode = info.Code,
            module = info.Module,
            severity = info.Severity,
            field = info.Field,
            detail = (string?)null,
            technicalCorrelationId = correlationId,
            correlationId
        })
        {
            StatusCode = StatusCodes.Status400BadRequest
        };
        result.ContentTypes.Add("application/problem+json");
        context.HttpContext.Response.Headers.CacheControl = "no-store";
        context.Result = result;
    }

    private static JsonException? FindJsonException(
        Exception? exception
    )
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is JsonException jsonException)
            {
                return jsonException;
            }
        }

        return null;
    }

    private static string? NormalizeField(
        string? field
    )
    {
        var normalized = field?.Trim().TrimStart('$').TrimStart('.');
        return string.IsNullOrWhiteSpace(normalized) ? null : normalized.ToLowerInvariant();
    }
}
