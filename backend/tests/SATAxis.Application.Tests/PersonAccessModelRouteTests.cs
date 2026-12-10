using SATAxis.Application.Auth;
using SATAxis.Api.Security;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Controllers;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class PersonAccessModelRouteTests
{
    [Fact]
    public void OnlyPersonLevelAccessModelRouteIsExposed()
    {
        var routes = typeof(PersonsController).GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .SelectMany(method => method.GetCustomAttributes<HttpPostAttribute>()
                .Select(attribute => (Method: method, Route: attribute.Template)))
            .ToArray();

        var route = Assert.Single(routes.Where(item => item.Route == "{id}/applyaccessmodel"));
        Assert.Equal(nameof(PersonsController.ApplyAccessModel), route.Method.Name);
        var requirements = route.Method.GetCustomAttributes<ResourcePermissionAttribute>()
            .SelectMany(attribute => attribute.GetRequirements()).OfType<ResourcePermissionRequirement>();
        Assert.Contains(requirements, requirement => requirement.AnyOf.SequenceEqual([PersonPermissions.SynchronizeAccess]));
        Assert.DoesNotContain(routes, item => item.Route is "{id}/applypositionmodel"
            or "{id}/positions/{positionId}/applymodel");
    }

    [Fact]
    public async Task MissingSynchronizationSelectionIsRejectedBeforeResolvingPerson()
    {
        var controller = new PersonsController(null!, null!, null!, null!, null!, null!, null!,
            null!, null!, null!);
        var result = await controller.ApplyAccessModel(Guid.NewGuid(), null, CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Theory]
    [InlineData("Desconocido", true, false, false)]
    [InlineData("LinkedApplications", true, false, true)]
    [InlineData("ConnectorApplications", false, false, false)]
    [InlineData("ConnectorApplications", true, true, false)]
    public async Task InvalidSynchronizationSelectionIsRejectedBeforeResolvingPerson(
        string scope, bool execute, bool dryRun, bool emptyAccounts)
    {
        var controller = new PersonsController(null!, null!, null!, null!, null!, null!, null!, null!, null!, null!);
        var result = await controller.ApplyAccessModel(Guid.NewGuid(), new PersonAccessImpactRequest(
            Execute: execute, DryRun: dryRun, Reason: "Revisar accesos", ApplicationScope: scope,
            AccountIds: emptyAccounts ? [] : null), CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(result);
    }
}
