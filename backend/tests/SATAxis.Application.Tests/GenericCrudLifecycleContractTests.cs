using System.Reflection;
using SATAxis.Application.Abstractions;
using SATAxis.Api.Controllers;

namespace SATAxis.Application.Tests;

public sealed class GenericCrudLifecycleContractTests
{
    [Theory]
    [InlineData(typeof(CrudController<>))]
    [InlineData(typeof(PublicDtoCrudController<,,>))]
    public void GenericControllersRequireAnExplicitDeletePolicy(Type controllerType)
    {
        var declaredMethods = controllerType.GetMethods(
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        var delete = Assert.Single(declaredMethods, method => method.Name == "Delete");
        var deleteViaPost = Assert.Single(declaredMethods, method => method.Name == "DeleteViaPost");

        Assert.True(delete.IsAbstract);
        Assert.True(deleteViaPost.IsAbstract);
    }

    [Fact]
    public void GenericCrudDoesNotExposeEntityDeletion()
    {
        var methods = typeof(ICrudService<>).GetMethods(
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        Assert.DoesNotContain(methods, method => method.Name.Contains("Delete", StringComparison.Ordinal));
        Assert.Contains(
            typeof(IInternalEntityDeletionService<>).GetMethods(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly),
            method => method.Name == "DeleteByInternalIdAsync");
    }

    [Fact]
    public void MatrixGroupDeclaresBothDeleteRoutesWithItsLifecyclePolicy()
    {
        var declaredMethods = typeof(MatrixGroupsController).GetMethods(
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        Assert.Single(declaredMethods, method => method.Name == "Delete");
        Assert.Single(declaredMethods, method => method.Name == "DeleteViaPost");
    }
}
