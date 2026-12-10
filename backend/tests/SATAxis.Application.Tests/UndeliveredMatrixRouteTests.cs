using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class UndeliveredMatrixRouteTests
{
    [Fact]
    public async Task MatrixControllersAreNotPublishedAsUserRoutes()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(SecurityMatricesController).Assembly.GetName().Name,
            EnvironmentName = "Testing"
        });
        builder.Configuration.Sources.Clear();
        builder.Services.AddControllers().AddApplicationPart(typeof(SecurityMatricesController).Assembly);

        await using var app = builder.Build();
        var actions = app.Services.GetRequiredService<IActionDescriptorCollectionProvider>()
            .ActionDescriptors.Items.OfType<ControllerActionDescriptor>().ToArray();

        Assert.Contains(actions, action => action.ControllerTypeInfo.AsType() == typeof(PersonsController));
        Assert.DoesNotContain(actions, action =>
            action.ControllerTypeInfo.AsType() == typeof(SecurityMatricesController)
            || action.ControllerTypeInfo.Name.StartsWith("SecurityMatrix", StringComparison.Ordinal)
            || action.ControllerTypeInfo.Name.StartsWith("Matrix", StringComparison.Ordinal));
    }
}
