using Microsoft.AspNetCore.Authorization;
using SATAxis.Application.Abstractions;

namespace SATAxis.Api.Security;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class ResourcePermissionAttribute(params string[] permissions) : AuthorizeAttribute, IAuthorizationRequirementData
{
    public IEnumerable<IAuthorizationRequirement> GetRequirements() => [new ResourcePermissionRequirement(permissions)];
}

internal sealed record ResourcePermissionRequirement(IReadOnlyList<string> AnyOf) : IAuthorizationRequirement;

internal sealed class ResourcePermissionHandler(IResourcePermissionEvaluator evaluator)
    : AuthorizationHandler<ResourcePermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, ResourcePermissionRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true) return;

        var cancellationToken = (context.Resource as HttpContext)?.RequestAborted ?? CancellationToken.None;
        var grants = await evaluator.ReadCurrentAsync(cancellationToken);
        if (requirement.AnyOf.Any(permission => grants.Contains(permission, StringComparer.Ordinal)))
            context.Succeed(requirement);
    }
}
