using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using SATAxis.Application.Common;

namespace SATAxis.Api.Serialization;

/// <summary>Valida la forma JSON de PUT y comandos explícitamente estrictos antes del binding.</summary>
public sealed class PutRequestInputResourceFilter(IOptions<JsonOptions> options) : IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        var parameter = context.ActionDescriptor.Parameters.FirstOrDefault(parameter =>
            typeof(PutRequest).IsAssignableFrom(parameter.ParameterType)
            || typeof(IStrictJsonRequest).IsAssignableFrom(parameter.ParameterType));
        if (!request.HasJsonContentType() || parameter is null)
        {
            await next();
            return;
        }

        request.EnableBuffering();
        try
        {
            using var document = await JsonDocument.ParseAsync(request.Body,
                new JsonDocumentOptions { MaxDepth = options.Value.JsonSerializerOptions.MaxDepth },
                context.HttpContext.RequestAborted);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new JsonException();
            var serializer = options.Value.JsonSerializerOptions;
            var comparer = serializer.PropertyNameCaseInsensitive ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
            UpdateJsonMembers.RejectDuplicates(document.RootElement, comparer);
            // JsonIgnore también ignora entradas entrantes: Disallow por sí solo no las rechaza.
            // La autoridad es el contrato JSON configurado, no los nombres CLR ni una lista manual.
            var allowed = serializer.GetTypeInfo(parameter.ParameterType).Properties
                .Where(property => property.Set is not null && !property.IsExtensionData)
                .Select(property => property.Name).ToHashSet(comparer);
            if (document.RootElement.EnumerateObject().Any(property => !allowed.Contains(property.Name)))
                throw new JsonException();
        }
        catch (JsonException)
        {
            context.Result = new BadRequestObjectResult(new { error = "La solicitud de edición debe ser un objeto JSON sin propiedades duplicadas ni campos ajenos al contrato." });
            return;
        }
        finally
        {
            request.Body.Position = 0;
        }
        await next();
    }
}
