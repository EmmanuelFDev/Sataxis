using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Mvc;

namespace SATAxis.Api.Security;

public sealed class DetailedAuthorizationMiddlewareResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _fallback = new();

    public async Task HandleAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        if (!authorizeResult.Forbidden)
        {
            await _fallback.HandleAsync(next, context, policy, authorizeResult);
            return;
        }

        var authorizationData = context.GetEndpoint()?.Metadata.GetOrderedMetadata<IAuthorizeData>()
            ?? Array.Empty<IAuthorizeData>();
        var roleGroups = authorizationData
            .Select(item => item.Roles)
            .Where(roles => !string.IsNullOrWhiteSpace(roles))
            .Select(roles => roles!
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray())
            .Where(roles => roles.Length > 0)
            .ToArray();
        var namedPolicies = authorizationData
            .Select(item => item.Policy)
            .Where(policyName => !string.IsNullOrWhiteSpace(policyName))
            .Select(policyName => policyName!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var problem = new ProblemDetails
        {
            Type = "about:blank",
            Title = "Acceso denegado",
            Status = StatusCodes.Status403Forbidden,
            Detail = BuildDetail(roleGroups, namedPolicies),
            Instance = context.Request.Path.Value,
        };
        problem.Extensions["errorCode"] = "AUTHORIZATION_DENIED";
        problem.Extensions["correlationId"] = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
        if (roleGroups.Length > 0)
            problem.Extensions["requiredRoleGroups"] = roleGroups;
        if (namedPolicies.Length > 0)
            problem.Extensions["requiredPolicies"] = namedPolicies;

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.Headers.CacheControl = "no-store";
        await context.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: context.RequestAborted);
    }

    private static string BuildDetail(IReadOnlyList<string[]> roleGroups, IReadOnlyList<string> namedPolicies)
    {
        if (roleGroups.Count == 1)
        {
            var roles = roleGroups[0];
            return roles.Length == 1
                ? $"El usuario autenticado no posee el rol requerido para esta acción: {roles[0]}."
                : $"El usuario autenticado no posee ninguno de los roles habilitados para esta acción: {string.Join(", ", roles)}.";
        }

        if (roleGroups.Count > 1)
        {
            var groups = roleGroups.Select(roles => $"({string.Join(" o ", roles)})");
            return $"El usuario autenticado no cumple todos los grupos de roles requeridos para esta acción: {string.Join(" y ", groups)}.";
        }

        if (namedPolicies.Count > 0)
            return $"El usuario autenticado no cumple la política de autorización requerida para esta acción: {string.Join(", ", namedPolicies)}.";

        return "El usuario autenticado no posee el permiso requerido para realizar esta acción.";
    }
}
