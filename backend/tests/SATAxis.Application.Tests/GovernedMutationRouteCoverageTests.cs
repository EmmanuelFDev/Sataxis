using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using SATAxis.Api.Controllers;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed class GovernedMutationRouteCoverageTests(ITestOutputHelper output)
{
    [Fact]
    public void GovernedEntitiesDoNotExposeTheDirectWritesOfAnInheritedCrudController()
    {
        var actions = DiscoverActions();
        var entities = ModelActionExecutionPolicies.Defaults.Select(x => x.EntityType)
            .ToHashSet(StringComparer.Ordinal);
        var governedActions = actions.Where(action => EntityType(action.ControllerTypeInfo.AsType()) is { } entity
            && entities.Contains(entity.Name)).ToArray();

        Assert.NotEmpty(governedActions);
        Assert.Contains(governedActions, action => action.ControllerTypeInfo.AsType() == typeof(PositionsController));
        Assert.Contains(actions, action => action.ControllerTypeInfo.AsType() == typeof(PersonsController)
            && action.ActionName == nameof(PersonsController.Create));
        foreach (var action in governedActions.OrderBy(Describe, StringComparer.Ordinal))
            output.WriteLine("Ruta de entidad gobernada: " + Describe(action));

        var directWrites = governedActions.Where(IsInheritedDirectWrite).Select(Describe).ToArray();
        Assert.True(directWrites.Length == 0,
            "Hay escrituras CRUD heredadas que no pasan por el comando de la entidad: " + string.Join("; ", directWrites));
    }

    [Fact]
    public void AdministrativeSidecarResourcesDoNotExposeGenericMutationRoutes()
    {
        var owners = new[]
        {
            typeof(TechnicalAccessResourcesController), typeof(TechnicalRoleOperationsController),
            typeof(TechnicalPermissionOperationsController), typeof(TechnicalRoleCompositionsController),
            typeof(AccountTechnicalConnectionsController), typeof(SysUserRolesController),
            typeof(SysUserGroupsController), typeof(SysGroupRolesController)
        }.ToHashSet();
        var actions = DiscoverActions().Where(action => owners.Contains(action.ControllerTypeInfo.AsType())).ToArray();
        foreach (var owner in owners) Assert.Contains(actions, action => action.ControllerTypeInfo.AsType() == owner);
        Assert.DoesNotContain(actions, action => action.ActionName is "Create" or "Update" or "UpdateViaPost" or "Delete" or "DeleteViaPost");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheGuardDetectsInheritedCreateUpdateAndThePostAlias(bool publicDto)
    {
        var actions = DiscoverActions(publicDto ? typeof(UnprotectedPublicPersonController) : typeof(UnprotectedPersonController));
        var directWrites = actions.Where(IsInheritedDirectWrite).ToArray();
        Assert.Equal(new[] { "Create", "Update", "UpdateViaPost" }, directWrites.Select(x => x.ActionName).OrderBy(x => x, StringComparer.Ordinal));
        Assert.All(directWrites, action => Assert.Equal(typeof(Person), EntityType(action.ControllerTypeInfo.AsType())));
    }

    private static ControllerActionDescriptor[] DiscoverActions(Type? onlyController = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var mvc = services.AddControllers().AddApplicationPart(typeof(PersonsController).Assembly);
        if (onlyController is not null)
            mvc.ConfigureApplicationPartManager(manager => manager.FeatureProviders.Add(new OnlyController(onlyController)));
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IActionDescriptorCollectionProvider>().ActionDescriptors.Items
            .OfType<ControllerActionDescriptor>().ToArray();
    }

    private static bool IsInheritedDirectWrite(ControllerActionDescriptor action)
    {
        if (!IsDirectCrud(action.MethodInfo.DeclaringType)) return false;
        if (action.ActionName is "Create" or "Update") return true;
        if (action.ActionName != "UpdateViaPost") return false;
        var update = action.ControllerTypeInfo.GetMethod("Update",
            action.MethodInfo.GetParameters().Select(parameter => parameter.ParameterType).ToArray())
            ?? throw new InvalidOperationException("El alias de actualización no conserva su acción de destino.");
        return IsDirectCrud(update.DeclaringType);
    }

    private static Type? EntityType(Type? controller)
    {
        for (var current = controller; current is not null; current = current.BaseType)
            if (IsDirectCrud(current)) return current.GetGenericArguments()[0];
        return null;
    }

    private static bool IsDirectCrud(Type? type)
        => type is { IsGenericType: true } && (type.GetGenericTypeDefinition() == typeof(CrudController<>)
            || type.GetGenericTypeDefinition() == typeof(PublicDtoCrudController<,,>));

    private static string Describe(ControllerActionDescriptor action)
        => $"{action.ControllerName}.{action.ActionName} [{action.AttributeRouteInfo?.Template}]";

    private sealed class OnlyController(Type controller) : IApplicationFeatureProvider<ControllerFeature>
    {
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            feature.Controllers.Clear();
            feature.Controllers.Add(controller.GetTypeInfo());
        }
    }

    [Route("api/pruebagobiernomodelo")]
    private sealed class UnprotectedPersonController(ICrudService<Person> crud) : CrudController<Person>(crud)
    {
        public override Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
            => Task.FromResult<IActionResult>(new NoContentResult());

        public override Task<IActionResult> DeleteViaPost(Guid id, CancellationToken cancellationToken)
            => Delete(id, cancellationToken);
    }

    [Route("api/pruebagobiernomodelopublico")]
    private sealed class UnprotectedPublicPersonController(ICrudService<Person> crud)
        : PublicDtoCrudController<Person, Person, Person>(crud)
    {
        protected override Task<OperationResult<Person>> ResolveAsync(Person request, CancellationToken cancellationToken)
            => Task.FromResult(OperationResult<Person>.Success(request));

        protected override Task<Person> ToResponseAsync(Person entity, CancellationToken cancellationToken)
            => Task.FromResult(entity);

        protected override Task<IReadOnlyList<Person>> ToResponsesAsync(IReadOnlyCollection<Person> entities, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<Person>>(entities.ToArray());

        public override Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
            => Task.FromResult<IActionResult>(new NoContentResult());

        public override Task<IActionResult> DeleteViaPost(Guid id, CancellationToken cancellationToken)
            => Delete(id, cancellationToken);
    }
}
