using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using SATAxis.Api.Controllers;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class SoDViolationEditingContractTests
{
    [Theory]
    [InlineData("Create")]
    [InlineData("Update")]
    [InlineData("UpdateViaPost")]
    [InlineData("Delete")]
    [InlineData("DeleteViaPost")]
    public void EvidenceCannotBeEditedThroughGenericActions(string action)
    {
        var method = typeof(SoDViolationsController).GetMethod(action)!;
        Assert.NotNull(method.GetCustomAttribute<NonActionAttribute>(true));
    }

    [Fact]
    public void EvidenceHasNoPutPatchOrUpdateAliasAction()
    {
        var actions = typeof(SoDViolationsController).GetMethods()
            .Where(method => method.GetCustomAttribute<NonActionAttribute>(true) is null)
            .SelectMany(method => method.GetCustomAttributes<HttpMethodAttribute>(true));

        Assert.DoesNotContain(actions, action =>
            action.HttpMethods.Any(verb => verb is "PUT" or "PATCH")
            || action.Template?.EndsWith("/update", StringComparison.Ordinal) == true);
    }

    [Theory]
    [InlineData("Get")]
    [InlineData("List")]
    [InlineData("Search")]
    [InlineData("GetDynamicById")]
    public void EvidenceQueriesRemainAvailable(string action)
    {
        var method = typeof(SoDViolationsController).GetMethod(action)!;
        Assert.Null(method.GetCustomAttribute<NonActionAttribute>(true));
        Assert.NotEmpty(method.GetCustomAttributes<HttpMethodAttribute>(true));
    }
}
