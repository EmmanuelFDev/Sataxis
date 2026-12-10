using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using SATAxis.Api.Serialization;

namespace SATAxis.Api.Diagnostics;

public sealed class PublicIdentifierResponseResultFilter : IAsyncResultFilter
{
    public async Task OnResultExecutionAsync(
        ResultExecutingContext context,
        ResultExecutionDelegate next
    )
    {
        if (context.Result is ObjectResult { Value: not null } result)
        {
            result.Value = PublicIdentifierResponseProjection.Project(result.Value);
            result.DeclaredType = typeof(JsonElement);
        }

        await next();
    }
}
