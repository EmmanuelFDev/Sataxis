using Microsoft.AspNetCore.Http;
using SATAxis.Api.Security;

namespace SATAxis.Application.Tests;

public sealed class SignalRHubQueryTokenTests
{
    [Theory]
    [InlineData("/api/hubs/executionqueue", true)]
    [InlineData("/api/hubs/executionqueue/negotiate", true)]
    [InlineData("/api/hubs/governedoperations", true)]
    [InlineData("/API/HUBS/GOVERNEDOPERATIONS/negotiate", true)]
    [InlineData("/api/hubs/governedoperations_other", false)]
    [InlineData("/api/hubs/other", false)]
    [InlineData("/api/executionqueue", false)]
    public void QueryTokenIsReadOnlyForTheTwoHubRoutes(string path, bool allowed)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Request.QueryString = QueryString.Create("access_token", "token-ficticio-de-prueba");

        Assert.Equal(allowed ? "token-ficticio-de-prueba" : null,
            SignalRHubQueryToken.Read(context.Request));
    }

    [Fact]
    public void HubRouteWithoutQueryTokenDoesNotOverrideBearerHeader()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/hubs/governedoperations";

        Assert.Null(SignalRHubQueryToken.Read(context.Request));
    }
}
