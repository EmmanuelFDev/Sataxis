using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using SATAxis.Api.Controllers;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class BackendRouteUniquenessTests
{
    [Fact]
    public void PublicApiDoesNotExposeNumericIdentifierRoutes()
    {
        var numericRoutes = EnumerateEndpoints()
            .Where(endpoint => endpoint.Route.Contains(":long}", StringComparison.OrdinalIgnoreCase)
                               || endpoint.Route.Contains("numericId", StringComparison.OrdinalIgnoreCase))
            .Select(endpoint => $"{endpoint.Verb} {endpoint.Route}: {endpoint.Action}")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Assert.True(
            numericRoutes.Length == 0,
            "La API pública todavía expone identificadores numéricos en rutas:\n" + string.Join("\n", numericRoutes));
    }

    [Fact]
    public void HttpVerbAndNormalizedRouteAreNotOwnedByDifferentActions()
    {
        var endpoints = EnumerateEndpoints().ToArray();
        var collisions = endpoints
            .GroupBy(x => $"{x.Verb} {NormalizeParameters(x.Route)}", StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Select(x => x.Action).Distinct(StringComparer.Ordinal).Count() > 1)
            .Select(group => $"{group.Key}: {string.Join(", ", group.Select(x => x.Action).Distinct())}")
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Assert.True(collisions.Length == 0,
            "Existen contratos HTTP ambiguos o duplicados:\n" + string.Join("\n", collisions));
    }

    private static IEnumerable<Endpoint> EnumerateEndpoints()
    {
        var controllerBase = typeof(ControllerBase);
        foreach (var controller in typeof(AuthController).Assembly.GetTypes()
                     .Where(type => !type.IsAbstract && controllerBase.IsAssignableFrom(type)))
        {
            var prefixes = controller.GetCustomAttributes<RouteAttribute>(true)
                .Select(x => x.Template ?? string.Empty)
                .DefaultIfEmpty(string.Empty)
                .ToArray();

            foreach (var method in controller.GetMethods(BindingFlags.Instance | BindingFlags.Public)
                         .Where(method => method.GetCustomAttribute<NonActionAttribute>(true) is null))
            {
                foreach (var http in method.GetCustomAttributes<HttpMethodAttribute>(true))
                {
                    foreach (var verb in http.HttpMethods)
                    {
                        var template = http.Template ?? string.Empty;
                        if (template.StartsWith("~/", StringComparison.Ordinal) || template.StartsWith("/", StringComparison.Ordinal))
                        {
                            yield return new Endpoint(verb, Expand(template.TrimStart('~', '/'), controller, method), $"{controller.Name}.{method.Name}");
                            continue;
                        }

                        foreach (var prefix in prefixes)
                        {
                            var route = string.Join('/', new[] { prefix.Trim('/'), template.Trim('/') }.Where(x => x.Length > 0));
                            yield return new Endpoint(verb, Expand(route, controller, method), $"{controller.Name}.{method.Name}");
                        }
                    }
                }
            }
        }
    }

    private static string Expand(
        string route,
        Type controller,
        MethodInfo method
    )
    {
        var controllerName = controller.Name.EndsWith("Controller", StringComparison.Ordinal)
            ? controller.Name[..^"Controller".Length]
            : controller.Name;
        return "/" + route
            .Replace("[controller]", controllerName, StringComparison.OrdinalIgnoreCase)
            .Replace("[action]", method.Name, StringComparison.OrdinalIgnoreCase)
            .Trim('/');
    }

    private static string NormalizeParameters(string route)
    {
        return Regex.Replace(route.TrimEnd('/'), @"\{(?<name>[^}:]+)(?::(?<constraint>[^}]+))?\}", match =>
        {
            var constraint = match.Groups["constraint"].Value.Trim();
            return constraint.Length == 0 ? "{value}" : $"{{{constraint.ToLowerInvariant()}}}";
        });
    }

    private sealed record Endpoint(
        string Verb,
        string Route,
        string Action
    );
}
