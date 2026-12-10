using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using SATAxis.Api.Security;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class DetailedAuthorizationMiddlewareResultHandlerTests
{
    [Fact]
    public async Task ForbiddenResponseExplainsTheExactRequiredRoleAndKeepsTechnicalTraceability()
    {
        var context = CreateContext(new AuthorizeAttribute { Roles = SysRoleCodes.SuperAdministrator });
        var handler = new DetailedAuthorizationMiddlewareResultHandler();

        await handler.HandleAsync(
            _ => Task.CompletedTask,
            context,
            new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build(),
            PolicyAuthorizationResult.Forbid());

        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body);
        var root = document.RootElement;

        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
        Assert.Equal("application/problem+json", context.Response.ContentType);
        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        Assert.Equal("Acceso denegado", root.GetProperty("title").GetString());
        Assert.Equal(
            "El usuario autenticado no posee el rol requerido para esta acción: SUPER_ADMIN.",
            root.GetProperty("detail").GetString());
        Assert.Equal("AUTHORIZATION_DENIED", root.GetProperty("errorCode").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("correlationId").GetString()));
        Assert.Equal("SUPER_ADMIN", root.GetProperty("requiredRoleGroups")[0][0].GetString());
    }

    [Fact]
    public async Task ForbiddenResponseExplainsAlternativeRolesWithoutClaimingAllAreRequired()
    {
        var context = CreateContext(new AuthorizeAttribute { Roles = SysRoleCodes.AdminRoles });
        var handler = new DetailedAuthorizationMiddlewareResultHandler();

        await handler.HandleAsync(
            _ => Task.CompletedTask,
            context,
            new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build(),
            PolicyAuthorizationResult.Forbid());

        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body);

        Assert.Equal(
            "El usuario autenticado no posee ninguno de los roles habilitados para esta acción: SUPER_ADMIN, IAM_ADMIN.",
            document.RootElement.GetProperty("detail").GetString());
    }

    private static DefaultHttpContext CreateContext(params object[] metadata)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/sysusers";
        context.Response.Body = new MemoryStream();
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(metadata), "prueba"));
        return context;
    }
}
