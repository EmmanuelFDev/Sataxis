using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using SATAxis.Api.Diagnostics;
using SATAxis.Api.Serialization;

namespace SATAxis.Application.Tests;

public sealed class PublicIdentifierResponseResultFilterTests
{
    [Fact]
    public void SingleProjectionAllocatesLessThanRepeatedProjectionForRepresentativePage()
    {
        var page = Enumerable.Range(1, 50).Select(id => new
        {
            id,
            publicId = Guid.Parse($"30000000-0000-4000-8000-{id:000000000000}"),
            name = $"Persona {id}",
            description = new string('x', 512)
        }).ToArray();

        for (var i = 0; i < 3; i++)
        {
            _ = PublicIdentifierResponseProjection.Project(page);
            _ = PublicIdentifierResponseProjection.Project(
                PublicIdentifierResponseProjection.Project(page));
        }

        var singleStart = GC.GetAllocatedBytesForCurrentThread();
        JsonElement single = default;
        for (var i = 0; i < 20; i++)
            single = PublicIdentifierResponseProjection.Project(page);
        var singleBytes = GC.GetAllocatedBytesForCurrentThread() - singleStart;

        var repeatedStart = GC.GetAllocatedBytesForCurrentThread();
        JsonElement repeated = default;
        for (var i = 0; i < 20; i++)
            repeated = PublicIdentifierResponseProjection.Project(
                PublicIdentifierResponseProjection.Project(page));
        var repeatedBytes = GC.GetAllocatedBytesForCurrentThread() - repeatedStart;

        Assert.Equal(single.GetRawText(), repeated.GetRawText());
        Assert.True(singleBytes < repeatedBytes,
            $"Proyección única: {singleBytes} bytes; doble: {repeatedBytes} bytes.");
        Console.WriteLine($"H9, 20 páginas sintéticas de 50 filas: una proyección {singleBytes} bytes; dos proyecciones {repeatedBytes} bytes.");
    }

    [Fact]
    public void ControllersLeaveThePublicProjectionToTheGlobalResultFilter()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName,
                   "backend", "src", "SATAxis.Api", "Program.cs")))
            directory = directory.Parent;
        var root = Assert.IsType<DirectoryInfo>(directory).FullName;
        var api = Path.Combine(root, "backend", "src", "SATAxis.Api");
        Assert.Contains("options.Filters.Add<PublicIdentifierResponseResultFilter>();",
            File.ReadAllText(Path.Combine(api, "Program.cs")), StringComparison.Ordinal);
        foreach (var file in new[] { "CrudController.cs", "DynamicEntityQueryExecution.cs",
                     "CertificationCampaignOperationsController.cs" })
            Assert.DoesNotContain("PublicIdentifierResponseProjection.Project(",
                File.ReadAllText(Path.Combine(api, "Controllers", file)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnprojectedJsonElementStillHasNumericIdentifiersRemoved()
    {
        var actionContext = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor());
        var largeMessage = new string('x', 200_000);
        var result = new OkObjectResult(JsonSerializer.SerializeToElement(new { id = 42L,
            publicId = Guid.Parse("30000000-0000-4000-8000-000000000001"), message = largeMessage }));
        var context = new ResultExecutingContext(actionContext, Array.Empty<IFilterMetadata>(), result, new object());

        await new PublicIdentifierResponseResultFilter().OnResultExecutionAsync(context,
            () => Task.FromResult(new ResultExecutedContext(actionContext,
                Array.Empty<IFilterMetadata>(), result, new object())));

        var payload = Assert.IsType<JsonElement>(result.Value);
        Assert.Equal(Guid.Parse("30000000-0000-4000-8000-000000000001"), payload.GetProperty("id").GetGuid());
        Assert.False(payload.TryGetProperty("publicId", out _));
        Assert.Equal(largeMessage, payload.GetProperty("message").GetString());
    }

    [Fact]
    public async Task NumericEntityIdentifiersAreRemovedFromEveryObjectResult()
    {
        var publicId = Guid.Parse("30000000-0000-4000-8000-000000000001");
        var actionContext = new ActionContext(
            new DefaultHttpContext(),
            new RouteData(),
            new ActionDescriptor());
        var objectResult = new OkObjectResult(new
        {
            personId = 42L,
            personPublicId = publicId,
            nested = new[] { new { technicalRoleId = 7L, externalId = "123" } }
        });
        var context = new ResultExecutingContext(
            actionContext,
            Array.Empty<IFilterMetadata>(),
            objectResult,
            new object());
        var filter = new PublicIdentifierResponseResultFilter();
        var nextCalled = false;

        await filter.OnResultExecutionAsync(context, Next);

        Assert.True(nextCalled);
        var payload = Assert.IsType<JsonElement>(objectResult.Value);
        Assert.False(payload.TryGetProperty("personId", out _));
        Assert.Equal(publicId, payload.GetProperty("personPublicId").GetGuid());
        var nested = payload.GetProperty("nested")[0];
        Assert.False(nested.TryGetProperty("technicalRoleId", out _));
        Assert.Equal("123", nested.GetProperty("externalId").GetString());
        Assert.Equal(typeof(JsonElement), objectResult.DeclaredType);
        return;

        Task<ResultExecutedContext> Next()
        {
            nextCalled = true;
            return Task.FromResult(new ResultExecutedContext(
                actionContext,
                Array.Empty<IFilterMetadata>(),
                objectResult,
                new object()));
        }
    }

    [Fact]
    public async Task LegacyPublicIdPropertyIsExposedOnlyAsCanonicalId()
    {
        var publicId = Guid.Parse("30000000-0000-4000-8000-000000000001");
        var actionContext = new ActionContext(
            new DefaultHttpContext(),
            new RouteData(),
            new ActionDescriptor());
        var objectResult = new OkObjectResult(new
        {
            id = 42L,
            publicId,
            nested = new { id = publicId, publicId }
        });
        var context = new ResultExecutingContext(
            actionContext,
            Array.Empty<IFilterMetadata>(),
            objectResult,
            new object());
        var filter = new PublicIdentifierResponseResultFilter();

        await filter.OnResultExecutionAsync(context, () => Task.FromResult(new ResultExecutedContext(
            actionContext,
            Array.Empty<IFilterMetadata>(),
            objectResult,
            new object())));

        var payload = Assert.IsType<JsonElement>(objectResult.Value);
        Assert.Equal(publicId, payload.GetProperty("id").GetGuid());
        Assert.False(payload.TryGetProperty("publicId", out _));
        var nested = payload.GetProperty("nested");
        Assert.Equal(publicId, nested.GetProperty("id").GetGuid());
        Assert.False(nested.TryGetProperty("publicId", out _));
    }
}
