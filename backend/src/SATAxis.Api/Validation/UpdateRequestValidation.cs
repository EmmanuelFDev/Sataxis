using Microsoft.AspNetCore.Mvc;
using SATAxis.Application.Common;

namespace SATAxis.Api.Validation;

public static class UpdateRequestValidation
{
    public static bool IsTypedUpdate(Type type) => typeof(PutRequest).IsAssignableFrom(type)
        || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(PatchRequest<>));

    public static ValidationProblemDetails CreateProblem(ActionContext context)
    {
        // El deserializador puede producir mensajes en inglés, nombres CLR o valores
        // recibidos. Conservar la ubicación del error, sin exponer ese texto técnico.
        var errors = context.ModelState.Where(entry => entry.Value is { Errors.Count: > 0 })
            .ToDictionary(entry => entry.Key, _ => new[]
            {
                "El campo falta o contiene un valor no admitido por el contrato de actualización."
            });
        return new ValidationProblemDetails(errors)
        {
            Title = "La solicitud contiene datos inválidos.",
            Status = StatusCodes.Status400BadRequest,
            Type = "about:blank",
            Instance = context.HttpContext.Request.Path
        };
    }
}
