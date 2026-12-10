using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace SATAxis.Api.Security;

internal static class ResourcePermissionEndpoints
{
    internal static ControllerActionEndpointConventionBuilder ApplyResourcePermissions(
        this ControllerActionEndpointConventionBuilder endpoints)
    {
        endpoints.Add(endpoint =>
        {
            var action = endpoint.Metadata.OfType<ControllerActionDescriptor>().SingleOrDefault();
            if (action is null || !action.ControllerTypeInfo.IsDefined(typeof(ResourcePermissionAttribute), inherit: false))
                return;

            var declared = action.ControllerTypeInfo.GetCustomAttributes<AuthorizeAttribute>(inherit: false)
                .Concat(action.MethodInfo.GetCustomAttributes<AuthorizeAttribute>(inherit: false))
                .Select(attribute => attribute.Roles).ToHashSet(StringComparer.Ordinal);
            // El controlador migrado declara su permiso de lectura. Quitar sólo
            // los Roles heredados de las bases genéricas, sin tocar restricciones explícitas.
            for (var index = endpoint.Metadata.Count - 1; index >= 0; index--)
            {
                if (endpoint.Metadata[index] is AuthorizeAttribute { Roles: { Length: > 0 } roles } attribute
                    && string.IsNullOrEmpty(attribute.Policy) && string.IsNullOrEmpty(attribute.AuthenticationSchemes)
                    && !declared.Contains(roles))
                    endpoint.Metadata.RemoveAt(index);
            }
        });
        return endpoints;
    }
}
