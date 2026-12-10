using System.Security.Claims;
using SATAxis.Application.Abstractions;

namespace SATAxis.Api.Security;

public sealed class CurrentSysUserResolutionMiddleware
{
    private readonly RequestDelegate _next;

    public CurrentSysUserResolutionMiddleware(
        RequestDelegate next
    )
    {
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        ISysUserIdentityResolver identityResolver
    )
    {
        var subject = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (context.User.Identity?.IsAuthenticated == true
            && Guid.TryParse(subject, out var publicId))
        {
            var session = context.Features.Get<SysUserSessionState>();
            var internalId = session?.PublicId == publicId
                ? session.InternalId
                : await identityResolver.ResolveActiveInternalIdAsync(publicId, context.RequestAborted);

            if (internalId.HasValue)
            {
                context.Items[CurrentSysUserService.SysUserIdItemKey] = internalId.Value;
            }
        }

        await _next(context);
    }
}
