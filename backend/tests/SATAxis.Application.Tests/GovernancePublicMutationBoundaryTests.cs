using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SATAxis.Api.Controllers;
using SATAxis.Application.Operations;
using System.Net;
using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed class GovernancePublicMutationBoundaryTests(ITestOutputHelper output)
{
    private static readonly Type[] QueryControllers =
    [
        typeof(SoDViolationsController), typeof(TechnicalAccessResourcesController),
        typeof(SecurityMatrixRowsController), typeof(MatrixTemplateFieldsController),
        typeof(MatrixImportCommitsController), typeof(MatrixImportFilesController),
        typeof(MatrixImportRowsController), typeof(SecurityMatrixApprovalsController),
        typeof(AccessChangeEntitySnapshotsController), typeof(AccessRemediationEvidenceController),
        typeof(PlatformAccessChangeEvidenceController), typeof(ConnectorRunLogsController),
        typeof(TechnicalRolePermissionsController), typeof(AgileStructureRoleTechnicalRolesController)
    ];

    [Fact]
    public void GovernedCatalogCannotExposeInheritedGenericWrites()
    {
        using var services = CreateServices();
        var entities = ModelActionExecutionPolicies.Defaults.Select(x => x.EntityType).ToHashSet(StringComparer.Ordinal);
        var inspected = new HashSet<string>();
        foreach (var action in Actions(services))
        {
            var entity = CrudEntity(action.ControllerTypeInfo.AsType());
            if (entity is null || !entities.Contains(entity.Name)) continue;
            inspected.Add(entity.Name);
            var owner = action.MethodInfo.DeclaringType!;
            Assert.False(IsGenericCrud(owner),
                $"{action.ControllerName}/{action.ActionName} conserva una escritura genérica sin su comando de gobierno.");
            output.WriteLine($"{entity.Name}: {action.AttributeRouteInfo?.Template} -> {owner.Name}.{action.MethodInfo.Name}");
        }
        Assert.Contains("Person", entities);
        Assert.Contains("Company", inspected);
        Assert.Contains("Position", inspected);
        Assert.Contains("TechnicalRole", inspected);
        Assert.Contains("Account", inspected);
        Assert.DoesNotContain("SoDViolation", entities);
    }

    [Fact]
    public void UnreleasedMatrixCatalogsHaveNoPublicRoutes()
    {
        using var services = CreateServices();
        var catalogs = new[] { typeof(MatrixGroupsController), typeof(MatrixTemplatesController), typeof(SecurityMatricesController) };
        var actions = services.GetRequiredService<IActionDescriptorCollectionProvider>()
            .ActionDescriptors.Items.OfType<ControllerActionDescriptor>();
        Assert.DoesNotContain(actions, action => catalogs.Contains(action.ControllerTypeInfo.AsType()));
    }

    [Fact]
    public void QueryOnlyControllersExposeQueriesWithoutAdministrativeWrites()
    {
        using var services = CreateServices();
        var descriptors = services.GetRequiredService<IActionDescriptorCollectionProvider>()
            .ActionDescriptors.Items.OfType<ControllerActionDescriptor>().ToArray();
        foreach (var controller in QueryControllers)
        {
            var actions = descriptors.Where(x => x.ControllerTypeInfo.AsType() == controller).ToArray();
            if (Attribute.IsDefined(controller, typeof(Microsoft.AspNetCore.Mvc.NonControllerAttribute)))
            {
                Assert.Empty(actions); // Matrices todavía no se publican en el producto.
                continue;
            }
            Assert.NotEmpty(actions);
            Assert.Contains(actions, x => x.ActionName == "Search");
            Assert.DoesNotContain(actions, x => IsMutation(x));
            Assert.All(actions, action => Assert.Contains(action.ActionName,
                new[] { "List", "Get", "Search", "GetDynamicById" }));
            foreach (var action in actions)
                output.WriteLine($"{controller.Name}: {action.AttributeRouteInfo?.Template} -> {action.ActionName}");
        }
    }

    [Fact]
    public async Task QueryOnlyHttpRoutesRejectAllGenericMutationFormsBeforeActivation()
    {
        // Sólo selección de rutas MVC reales. No registra servicios de negocio ni accede a una BD.
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing", ApplicationName = typeof(SoDViolationsController).Assembly.GetName().Name
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(SoDViolationsController).Assembly)
            .ConfigureApplicationPartManager(manager => manager.FeatureProviders.Add(new QueryOnlyFeature()));
        await using var app = builder.Build();
        app.MapControllers();
        var descriptors = app.Services.GetRequiredService<IActionDescriptorCollectionProvider>()
            .ActionDescriptors.Items.OfType<ControllerActionDescriptor>().ToArray();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        foreach (var controller in QueryControllers.Where(controller =>
                     !Attribute.IsDefined(controller, typeof(Microsoft.AspNetCore.Mvc.NonControllerAttribute))))
        {
            var route = descriptors.Single(x => x.ControllerTypeInfo.AsType() == controller && x.ActionName == "Search")
                .AttributeRouteInfo!.Template![..^"/search".Length];
            var id = Guid.NewGuid();
            foreach (var (method, suffix) in new[]
            {
                (HttpMethod.Post, ""), (HttpMethod.Put, $"/{id}"), (HttpMethod.Patch, $"/{id}"),
                (HttpMethod.Post, $"/{id}/update"), (HttpMethod.Delete, $"/{id}"), (HttpMethod.Post, $"/{id}/delete")
            })
            {
                using var request = new HttpRequestMessage(method, route + suffix)
                { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
                using var response = await client.SendAsync(request);
                Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed,
                    $"{method} /{route}{suffix}: {(int)response.StatusCode}; no debe alcanzar servicios de negocio.");
            }
        }
        await app.StopAsync();
    }

    private static ServiceProvider CreateServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers().AddApplicationPart(typeof(SoDViolationsController).Assembly);
        return services.BuildServiceProvider();
    }

    private static IEnumerable<ControllerActionDescriptor> Actions(IServiceProvider services) =>
        services.GetRequiredService<IActionDescriptorCollectionProvider>().ActionDescriptors.Items
            .OfType<ControllerActionDescriptor>().Where(IsMutation);

    private static bool IsMutation(ControllerActionDescriptor action) =>
        action.ActionName is "Create" or "Update" or "UpdateViaPost" or "Delete" or "DeleteViaPost"
        || action.ActionConstraints?.OfType<HttpMethodActionConstraint>()
            .Any(x => x.HttpMethods.Any(method => method is "PUT" or "PATCH" or "DELETE")) == true;

    private static Type? CrudEntity(Type? controller)
    {
        while (controller is not null)
        {
            if (IsGenericCrud(controller)) return controller.GetGenericArguments()[0];
            controller = controller.BaseType;
        }
        return null;
    }

    private static bool IsGenericCrud(Type type) => type.IsGenericType
        && (type.GetGenericTypeDefinition() == typeof(CrudController<>)
            || type.GetGenericTypeDefinition() == typeof(PublicDtoCrudController<,,>));

    private sealed class QueryOnlyFeature : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            foreach (var controller in feature.Controllers.ToArray())
                if (!QueryControllers.Contains(controller.AsType())) feature.Controllers.Remove(controller);
        }
    }
}
