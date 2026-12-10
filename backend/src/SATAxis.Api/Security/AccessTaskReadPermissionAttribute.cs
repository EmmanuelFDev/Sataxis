using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Application.Auth;
using System.Reflection;

namespace SATAxis.Api.Security;

/// <summary>Incluye Roles personalizados con permiso vigente, sin depender sólo de códigos fijos del token.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AccessTaskReadPermissionAttribute : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (context.HttpContext.User.Identity?.IsAuthenticated != true) { context.Result = new ChallengeResult(); return; }
        var services = context.HttpContext.RequestServices;
        var method = (context.ActionDescriptor as ControllerActionDescriptor)?.MethodInfo;
        var ct = context.HttpContext.RequestAborted;
        // Gobierno y el contexto de un Desvío tienen sus propios permisos de consulta en la política de autorización.
        if (method?.GetCustomAttributes<ResourcePermissionAttribute>().SelectMany(attribute => attribute.GetRequirements())
            .OfType<ResourcePermissionRequirement>().Any(requirement =>
                requirement.AnyOf.SequenceEqual([ActionGovernancePolicyPermissions.Read])
                || requirement.AnyOf.SequenceEqual([ConfigurationPermissions.Read])
                || requirement.AnyOf.SequenceEqual([AccessDeviationPermissions.Read])) == true) return;
        if (method?.GetCustomAttribute<ChangeTaskOperationAttribute>() is { } operation)
        {
            if (!await services.GetRequiredService<IChangeTaskAuthorization>().CanOperateAsync(operation.Action, ct))
                context.Result = new ForbidResult();
            return;
        }
        var center = services.GetRequiredService<IUserNotificationCenterService>();
        if (method?.GetCustomAttribute<ApprovalActorCapabilityAttribute>() is not null && await center.CanUseCenterAsync(ct)) return;
        if (await center.CanConsultAccessChangesAsync(ct)) return;
        if (method?.GetCustomAttribute<AssignedApprovalAttribute>() is { } approval
            && Guid.TryParse(context.RouteData.Values[approval.IdParameter]?.ToString(), out var taskId)
            && await services.GetRequiredService<IChangeTaskAuthorization>().CanDecideAsync(approval.SourceType, taskId, ct)) return;
        context.Result = new ForbidResult();
    }
}

[AttributeUsage(AttributeTargets.Method)]
internal sealed class ChangeTaskOperationAttribute(ChangeTaskAction action) : Attribute
{
    public ChangeTaskAction Action { get; } = action;
}

[AttributeUsage(AttributeTargets.Method)]
internal sealed class AssignedApprovalAttribute(string sourceType, string idParameter) : Attribute
{
    public string SourceType { get; } = sourceType;
    public string IdParameter { get; } = idParameter;
}

[AttributeUsage(AttributeTargets.Method)]
internal sealed class ApprovalActorCapabilityAttribute : Attribute { }
