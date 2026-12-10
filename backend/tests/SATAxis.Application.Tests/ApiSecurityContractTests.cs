using SATAxis.Api.Security;
using SATAxis.Application.Auth;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using SATAxis.Api.Controllers;
using SATAxis.Api.Hubs;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ApiSecurityContractTests
{
    [Fact]
    public void GovernedRealtimeHubExposesOnlySafeEventsToAuthenticatedUsers()
    {
        var governedAuthorization = Assert.Single(
            typeof(GovernedOperationsHub).GetCustomAttributes<AuthorizeAttribute>(true));
        Assert.True(string.IsNullOrWhiteSpace(governedAuthorization.Roles));

        var operationalAuthorization = Assert.Single(
            typeof(ExecutionQueueHub).GetCustomAttributes<AuthorizeAttribute>(true));
        Assert.True(string.IsNullOrWhiteSpace(operationalAuthorization.Roles));
        Assert.Equal(
            new[]
            {
                nameof(GovernedOperationsDeltaDto.Cursor),
                nameof(GovernedOperationsDeltaDto.Changes),
                nameof(GovernedOperationsDeltaDto.StreamId)
            },
            typeof(GovernedOperationsDeltaDto).GetProperties().Select(x => x.Name));
        Assert.Equal(typeof(Guid), typeof(GovernedOperationsDeltaDto)
            .GetProperty(nameof(GovernedOperationsDeltaDto.StreamId))!.PropertyType);
        Assert.Equal(
            new[]
            {
                nameof(GovernedOperationRealtimeChangeDto.OperationId),
                nameof(GovernedOperationRealtimeChangeDto.EntityType),
                nameof(GovernedOperationRealtimeChangeDto.EntityId),
                nameof(GovernedOperationRealtimeChangeDto.ChangeKind)
            },
            typeof(GovernedOperationRealtimeChangeDto).GetProperties().Select(x => x.Name));
    }

    [Fact]
    public void OnlyLoginMayBeAnonymous()
    {
        var anonymousActions = ControllerActions()
            .Where(x => x.Method.GetCustomAttribute<AllowAnonymousAttribute>(true) is not null
                        || x.Controller.GetCustomAttribute<AllowAnonymousAttribute>(true) is not null)
            .Select(x => $"{x.Controller.Name}.{x.Method.Name}")
            .OrderBy(x => x)
            .ToArray();

        Assert.Equal(new[] { "AuthController.Login" }, anonymousActions);
    }

    [Fact]
    public void MutatingActionsRequireExplicitAuthorization()
    {
        var failures = ControllerActions()
            .Where(x => IsMutating(x.Method))
            .Where(x => x.Method.GetCustomAttribute<AllowAnonymousAttribute>(true) is null)
            .Where(x => !HasExplicitAuthorization(x.Controller, x.Method))
            .Select(x => $"{x.Controller.Name}.{x.Method.Name}")
            .OrderBy(x => x)
            .ToArray();

        Assert.True(failures.Length == 0,
            "Las acciones mutables deben declarar autorización explícita: " + string.Join(", ", failures));
    }

    [Fact]
    public void LegacyPerItemCampaignLifecycleIsNotExposed()
    {
        var actionNames = new[] { "Schedule", "Start", "Pause", "Resume", "Cancel", "Close" };

        foreach (var actionName in actionNames)
            Assert.Null(typeof(CertificationCampaignsController).GetMethod(actionName));
    }

    [Fact]
    public void CertificationDraftEditingRequiresThePermissionForEachAction()
    {
        var actions = new (string Action, string Permission)[]
        {
            ("GetDraftForEdit", CertificationCampaignPermissions.Read),
            ("GetCampaignForClone", CertificationCampaignPermissions.Create),
            ("UpdateDraft", CertificationCampaignPermissions.UpdateAttributes),
            ("CloneAsDraft", CertificationCampaignPermissions.Create),
            ("ScheduleDraft", CertificationCampaignPermissions.Schedule),
            ("ReprogramScheduled", CertificationCampaignPermissions.Schedule),
            ("CancelScheduled", CertificationCampaignPermissions.CancelSchedule),
            ("PauseRecurrence", CertificationCampaignPermissions.PauseSchedule),
            ("ResumeRecurrence", CertificationCampaignPermissions.ResumeSchedule),
            ("CancelRecurrence", CertificationCampaignPermissions.CancelSchedule)
        };
        foreach (var (action, permission) in actions)
        {
            var method = typeof(CertificationWorkbenchController).GetMethod(action)!;
            var requirements = method.GetCustomAttributes<ResourcePermissionAttribute>(true)
                .SelectMany(attribute => attribute.GetRequirements()).OfType<ResourcePermissionRequirement>();
            Assert.Contains(requirements, requirement => requirement.AnyOf.SequenceEqual([permission]));
        }
        Assert.NotNull(typeof(CertificationWorkbenchController).GetMethod("VerifyRun"));
    }

    [Fact]
    public void BootstrapAuthorizationFallbackIsExplicitAndFailsClosed()
    {
        var root = FindRepositoryRoot();
        var source = File.ReadAllText(Path.Combine(
            root, "backend", "src", "SATAxis.Infrastructure", "Services", "AuthService.cs"));

        Assert.Contains("SATAxis:Bootstrap:EnableEmergencyRoleFallback", source, StringComparison.Ordinal);
        Assert.Contains("SATAXIS_BOOTSTRAP_ENABLE_EMERGENCY_ROLE_FALLBACK", source, StringComparison.Ordinal);
        Assert.Contains("SATAXIS_SEED_PASSWORD", source, StringComparison.Ordinal);
        Assert.DoesNotContain("?? \"superadmin\"", source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("superadmin@iam.local", source, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ApiPipelineEnforcesValidationRateLimitingAndNoStore()
    {
        var root = FindRepositoryRoot();
        var source = File.ReadAllText(Path.Combine(root, "backend", "src", "SATAxis.Api", "Program.cs"));

        Assert.Contains("FallbackPolicy", source, StringComparison.Ordinal);
        Assert.Contains("FluentValidationActionFilter", source, StringComparison.Ordinal);
        Assert.Contains("UseRateLimiter", source, StringComparison.Ordinal);
        Assert.Contains("no-store, no-cache, must-revalidate", source, StringComparison.Ordinal);
        Assert.Contains("ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 }", source, StringComparison.Ordinal);
        Assert.Contains("IncludeErrorDetails = false", source, StringComparison.Ordinal);
        Assert.Contains("FrontendCorsPolicy.Configure(policy, configuredOrigins)", source, StringComparison.Ordinal);
        Assert.Contains("UseCors(\"frontend\")", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ControllersDoNotExposeActionsWithoutHttpVerb()
    {
        var failures = ControllerActions()
            .Where(x => x.Method.GetCustomAttributes<HttpMethodAttribute>(true).Any() is false)
            .Select(x => $"{x.Controller.Name}.{x.Method.Name}")
            .OrderBy(x => x)
            .ToArray();

        Assert.True(failures.Length == 0,
            "Acciones públicas sin verbo HTTP explícito: " + string.Join(", ", failures));
    }

    private static IEnumerable<(Type Controller, MethodInfo Method)> ControllerActions()
    {
        var controllerBase = typeof(ControllerBase);
        return typeof(AuthController).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && controllerBase.IsAssignableFrom(type) && type.Name.EndsWith("Controller", StringComparison.Ordinal)
                && type.GetCustomAttribute<NonControllerAttribute>(true) is null)
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(method => method.DeclaringType != typeof(ControllerBase)
                                 && method.DeclaringType != typeof(object)
                                 && method.GetCustomAttribute<NonActionAttribute>(true) is null
                                 && (method.DeclaringType == type || method.GetCustomAttributes<HttpMethodAttribute>(true).Any()))
                .Select(method => (type, method)));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, "frontend", "src"))
                && Directory.Exists(Path.Combine(directory.FullName, "backend", "src")))
            {
                return directory.FullName;
            }
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("No se pudo localizar la raíz del repositorio SATAxis.");
    }

    private static bool IsMutating(MethodInfo method)
    {
        return method.GetCustomAttributes<HttpMethodAttribute>(true)
            .SelectMany(attribute => attribute.HttpMethods)
            .Any(verb => verb is "POST" or "PUT" or "PATCH" or "DELETE");
    }

    private static bool HasExplicitAuthorization(
        Type controller,
        MethodInfo method
    )
    {
        return method.GetCustomAttributes<AuthorizeAttribute>(true)
            .Concat(controller.GetCustomAttributes<AuthorizeAttribute>(true))
            .Any(attribute => !string.IsNullOrWhiteSpace(attribute.Roles))
            || method.GetCustomAttributes<ResourcePermissionAttribute>(true)
                .Concat(controller.GetCustomAttributes<ResourcePermissionAttribute>(true))
                .SelectMany(attribute => attribute.GetRequirements()).OfType<ResourcePermissionRequirement>()
                .Any(requirement => requirement.AnyOf.Count != 0 && requirement.AnyOf.All(key =>
                    ResourcePermissionCatalog.IsAssignable(key) || UnavailableModelResources.ContainsPermission(key)
                        && ResourcePermissionCatalog.All.Any(permission => permission.Key == key)))
            // Estos endpoints resuelven y comprueban el permiso específico dentro de la acción.
            || (controller == typeof(AgileEnterpriseController) && method.Name is
                nameof(AgileEnterpriseController.CreateStructure) or nameof(AgileEnterpriseController.DeleteStructure))
            || (controller == typeof(CatalogApprovalPreviewController) && method.Name == nameof(CatalogApprovalPreviewController.Preview))
            // Consultas POST. El recurso se resuelve a partir del cuerpo y se autoriza antes de leerlo.
            || (controller == typeof(EnterpriseLookupsController) && method.Name == nameof(EnterpriseLookupsController.ByIds))
            || (controller == typeof(GovernedOperationsController) && method.Name == nameof(GovernedOperationsController.GetStates))
            || controller.GetCustomAttribute<SATAxis.Api.Security.AccessTaskReadPermissionAttribute>(true) is not null
            || controller.GetCustomAttribute<SATAxis.Api.Security.PersonalNotificationAccessAttribute>(true) is not null
            || controller.GetCustomAttribute<SATAxis.Api.Security.PersonalQueryCancellationAccessAttribute>(true) is not null;
    }
}
