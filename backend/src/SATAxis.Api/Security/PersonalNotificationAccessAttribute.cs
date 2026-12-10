using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using SATAxis.Application.Notifications;

namespace SATAxis.Api.Security;

/// <summary>El centro es personal: requiere sesión activa y su servicio comprueba la titularidad en cada operación.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class PersonalNotificationAccessAttribute : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (context.HttpContext.User.Identity?.IsAuthenticated != true) { context.Result = new ChallengeResult(); return; }
        var center = context.HttpContext.RequestServices.GetRequiredService<IUserNotificationCenterService>();
        if (!await center.CanUseCenterAsync(context.HttpContext.RequestAborted)) context.Result = new ForbidResult();
    }
}
