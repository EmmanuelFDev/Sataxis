using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using SATAxis.Api.Controllers;

namespace SATAxis.Application.Tests;

public sealed class AccountDiscoveryAuthorizationTests
{
    [Theory]
    [InlineData(typeof(AccountDiscoveriesController))]
    [InlineData(typeof(AccountPoliciesController))]
    [InlineData(typeof(AccountDiscoveryExecutionsController))]
    [InlineData(typeof(AccountDiscoveryObservationsController))]
    [InlineData(typeof(AccountOwnershipResolutionsController))]
    public void DiscoveryInputsAndOwnershipDecisionsRequireExplicitAuthorization(Type controller)
    {
        var permissions = controller.GetCustomAttributes<ResourcePermissionAttribute>()
            .SelectMany(attribute => attribute.GetRequirements()).OfType<ResourcePermissionRequirement>()
            .SelectMany(requirement => requirement.AnyOf).ToArray();
        if (controller == typeof(AccountDiscoveriesController) || controller == typeof(AccountOwnershipResolutionsController))
            Assert.Contains(AccountPermissions.Read, permissions);
        else if (controller == typeof(AccountPoliciesController))
        {
            var preview = controller.GetMethod(nameof(AccountPoliciesController.Preview))!;
            var requirements = preview.GetCustomAttributes<ResourcePermissionAttribute>()
                .SelectMany(attribute => attribute.GetRequirements()).OfType<ResourcePermissionRequirement>();
            Assert.Contains(requirements, requirement => requirement.AnyOf.SequenceEqual([AccountPermissions.EvaluateNamePolicy]));
        }
        else
            Assert.Equal(new[] { AccountPermissions.Read, AccountPermissions.ReadDiscovery, ConnectorPermissions.Read, PersonPermissions.Read },
                permissions.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(controller.GetCustomAttributes<AuthorizeAttribute>(), attribute => !string.IsNullOrEmpty(attribute.Roles));
        Assert.Null(controller.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.All(controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly),
            method => Assert.Null(method.GetCustomAttribute<AllowAnonymousAttribute>()));
    }
}
