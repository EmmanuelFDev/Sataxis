using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using SATAxis.Api.Diagnostics;
using SATAxis.Application.DynamicQueries;

namespace SATAxis.Application.Tests;

public sealed class PublicIdentifierInputResourceFilterTests
{
    [Fact]
    public async Task NumericEntityIdentifierIsRejectedBeforeModelBinding()
    {
        var context = CreateContext("{\"personId\":123}");
        var filter = new PublicIdentifierInputResourceFilter();
        var nextCalled = false;

        var exception = await Assert.ThrowsAsync<DynamicEntityQueryException>(() =>
            filter.OnResourceExecutionAsync(context, Next));

        Assert.False(nextCalled);
        Assert.Equal("PUBLIC_IDENTIFIER_INVALID", exception.Code);
        Assert.Equal("personId", exception.Field);
        Assert.Contains("identificador público válido", exception.Message, StringComparison.Ordinal);
        Assert.Equal(0, context.HttpContext.Request.Body.Position);
        return;

        Task<ResourceExecutedContext> Next()
        {
            nextCalled = true;
            return Task.FromResult(new ResourceExecutedContext(context, Array.Empty<IFilterMetadata>()));
        }
    }

    [Fact]
    public async Task ContextualExternalIdentifiersMayRemainNumericStrings()
    {
        var context = CreateContext(
            "{\"externalId\":\"123\",\"employeeId\":\"456\",\"correlationId\":\"789\"}");
        var filter = new PublicIdentifierInputResourceFilter();
        var nextCalled = false;

        await filter.OnResourceExecutionAsync(context, Next);

        Assert.True(nextCalled);
        Assert.Equal(0, context.HttpContext.Request.Body.Position);
        return;

        Task<ResourceExecutedContext> Next()
        {
            nextCalled = true;
            return Task.FromResult(new ResourceExecutedContext(context, Array.Empty<IFilterMetadata>()));
        }
    }

    private static ResourceExecutingContext CreateContext(string json)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = HttpMethods.Post;
        httpContext.Request.ContentType = "application/json";
        httpContext.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        httpContext.Request.ContentLength = httpContext.Request.Body.Length;

        var actionContext = new Microsoft.AspNetCore.Mvc.ActionContext(
            httpContext,
            new RouteData(),
            new ActionDescriptor(),
            new ModelStateDictionary());

        return new ResourceExecutingContext(
            actionContext,
            Array.Empty<IFilterMetadata>(),
            Array.Empty<IValueProviderFactory>());
    }
}
