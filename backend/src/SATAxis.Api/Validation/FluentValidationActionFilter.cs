using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace SATAxis.Api.Validation;

/// <summary>
/// Ejecuta de forma centralizada los validadores registrados para los contratos HTTP.
/// Los controladores no necesitan duplicar reglas ni conocer su implementación.
/// </summary>
public sealed class FluentValidationActionFilter : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(
        ActionExecutingContext context,
        ActionExecutionDelegate next
    )
    {
        foreach (var argument in context.ActionArguments)
        {
            if (argument.Value is null)
            {
                continue;
            }

            if (argument.Value is Guid publicId
                && publicId == Guid.Empty
                && context.RouteData.Values.ContainsKey(argument.Key))
            {
                context.ModelState.AddModelError(
                    argument.Key,
                    "El identificador público no puede ser un GUID vacío.");
                continue;
            }

            var modelType = argument.Value.GetType();
            var validatorType = typeof(IValidator<>).MakeGenericType(modelType);
            if (context.HttpContext.RequestServices.GetService(validatorType) is not IValidator validator)
            {
                continue;
            }

            var validationContextType = typeof(ValidationContext<>).MakeGenericType(modelType);
            if (Activator.CreateInstance(validationContextType, argument.Value) is not IValidationContext validationContext)
            {
                throw new InvalidOperationException($"No se pudo crear el contexto de validación para {modelType.Name}.");
            }

            var result = await validator.ValidateAsync(validationContext, context.HttpContext.RequestAborted);
            foreach (var error in result.Errors.Where(error => error is not null))
            {
                var key = string.IsNullOrWhiteSpace(error.PropertyName)
                    ? argument.Key
                    : error.PropertyName;
                context.ModelState.AddModelError(key, error.ErrorMessage);
            }
        }

        if (!context.ModelState.IsValid)
        {
            context.Result = new BadRequestObjectResult(new ValidationProblemDetails(context.ModelState)
            {
                Title = "La solicitud contiene datos inválidos.",
                Status = StatusCodes.Status400BadRequest,
                Type = "about:blank",
                Instance = context.HttpContext.Request.Path
            });
            return;
        }

        await next();
    }
}
