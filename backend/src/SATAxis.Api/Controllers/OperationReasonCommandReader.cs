using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;

namespace SATAxis.Api.Controllers;

/// <summary>Lee la metadata explícita de una acción que no tiene atributos de entidad.</summary>
internal static class OperationReasonCommandReader
{
    public static async Task<string?> ReadAsync(HttpRequest? request, CancellationToken cancellationToken)
    {
        if (request is null || request.ContentLength == 0
            || (request.ContentLength is null && request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody != true)) return null;
        if (!request.HasJsonContentType()) throw new ValidationException("El cuerpo de la operación debe ser JSON.");
        using var document = await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellationToken);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new ValidationException("El cuerpo de la operación debe ser un objeto JSON.");
        var seen = false;
        string? reason = null;
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (!property.Name.Equals("operationReason", StringComparison.OrdinalIgnoreCase) || seen)
                throw new ValidationException("El cuerpo contiene una propiedad desconocida o repetida.");
            seen = true;
            if (property.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                throw new ValidationException("El motivo debe ser texto o nulo.");
            reason = property.Value.ValueKind == JsonValueKind.Null ? null : property.Value.GetString();
        }
        return reason;
    }
}
