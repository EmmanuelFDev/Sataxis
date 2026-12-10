using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using SATAxis.Api.Controllers;

namespace SATAxis.Application.Tests;

public sealed class StatusMutationEndpointContractTests
{
    [Fact]
    public void ConfiguredEntityStatusUsesPutOrPatchInsteadOfActivateDeactivateRoutes()
    {
        var controllers = new[]
        {
            typeof(BusinessApplicationsController),
            typeof(AccessChangeTasksController),
            typeof(AccessGovernancePoliciesController),
            typeof(PersonApplicationConnectorAccountRecipientsController)
        };

        var templates = controllers
            .SelectMany(controller => controller.GetMethods(BindingFlags.Instance | BindingFlags.Public))
            .SelectMany(method => method.GetCustomAttributes<HttpMethodAttribute>(true))
            .Select(attribute => attribute.Template ?? string.Empty)
            .ToArray();

        Assert.DoesNotContain(templates, template =>
            template.EndsWith("/activate", StringComparison.OrdinalIgnoreCase)
            || template.EndsWith("/deactivate", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(typeof(BusinessApplicationsController).GetMethods(), HasPatch);
        Assert.Contains(typeof(AccessChangeTasksController).GetMethods(), HasPatch);
        Assert.Contains(typeof(AccessGovernancePoliciesController).GetMethods(), HasPatch);
        Assert.Contains(typeof(PersonApplicationConnectorAccountRecipientsController).GetMethods(), HasPatch);
    }

    [Fact]
    public void DemoLifecycleRemainsAnExplicitCommand()
    {
        var templates = typeof(EnterpriseConfigurationController)
            .GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .SelectMany(method => method.GetCustomAttributes<HttpPostAttribute>(true))
            .Select(attribute => attribute.Template)
            .ToArray();

        Assert.Contains("demo/activate", templates);
        Assert.Contains("demo/deactivate", templates);
    }

    private static bool HasPatch(MethodInfo method) =>
        method.GetCustomAttributes<HttpPatchAttribute>(true).Any();
}
