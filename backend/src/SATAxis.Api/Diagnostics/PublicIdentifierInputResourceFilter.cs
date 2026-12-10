using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Filters;
using SATAxis.Application.Common;

namespace SATAxis.Api.Diagnostics;

public sealed class PublicIdentifierInputResourceFilter : IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(
        ResourceExecutingContext context,
        ResourceExecutionDelegate next
    )
    {
        var request = context.HttpContext.Request;
        if (!ShouldInspect(request))
        {
            await next();
            return;
        }

        request.EnableBuffering();
        if (request.Body.CanSeek)
        {
            request.Body.Position = 0;
        }

        try
        {
            using var document = await JsonDocument.ParseAsync(
                request.Body,
                cancellationToken: context.HttpContext.RequestAborted);
            PublicIdentifierInputValidator.RejectNumericEntityIdentifiers(document.RootElement);
        }
        catch (JsonException)
        {
            // El model binder conserva la responsabilidad de informar JSON malformado.
        }
        finally
        {
            if (request.Body.CanSeek)
            {
                request.Body.Position = 0;
            }
        }

        await next();
    }

    private static bool ShouldInspect(
        HttpRequest request
    )
    {
        return request.HasJsonContentType()
               && !HttpMethods.IsGet(request.Method)
               && !HttpMethods.IsHead(request.Method)
               && !HttpMethods.IsOptions(request.Method);
    }
}
