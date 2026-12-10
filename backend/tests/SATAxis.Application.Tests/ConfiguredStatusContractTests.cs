using System.ComponentModel.DataAnnotations;
using System.Reflection;
using SATAxis.Application.DynamicQueries;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Application.Positions;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed class ConfiguredStatusContractTests
{
    [Theory]
    [InlineData(typeof(PutTechnicalRoleRequest))]
    [InlineData(typeof(PutTechnicalPermissionRequest))]
    [InlineData(typeof(SaveTechnicalRoleModelRequest))]
    [InlineData(typeof(SaveTechnicalPermissionModelRequest))]
    [InlineData(typeof(SaveTechnicalRoleRequest))]
    [InlineData(typeof(SaveTechnicalPermissionRequest))]
    public void TechnicalAccessOnlyAcceptsActiveAndInactiveAliases(Type type)
    {
        var attribute = StatusValidation(type);

        Assert.NotNull(attribute);
        Assert.True(attribute.IsValid("Active"));
        Assert.True(attribute.IsValid("Inactive"));
        Assert.True(attribute.IsValid("Activo"));
        Assert.True(attribute.IsValid("Inactivo"));
        Assert.False(attribute.IsValid("Draft"));
        Assert.False(attribute.IsValid("Archived"));
        Assert.False(attribute.IsValid("Temporal"));
    }

    [Theory]
    [InlineData(typeof(TechnicalAccessResource))]
    [InlineData(typeof(TechnicalAccessResourceDefinitionModel))]
    [InlineData(typeof(PutTechnicalRoleResourceRequest))]
    [InlineData(typeof(PutTechnicalPermissionResourceRequest))]
    [InlineData(typeof(SaveTechnicalAccessResourceRequest))]
    [InlineData(typeof(TechnicalAccessResourceResponse))]
    [InlineData(typeof(TechnicalAccessResourceDynamicQueryDto))]
    public void TechnicalAccessResourceContractsHaveNoConfiguredStatus(Type type)
    {
        Assert.Null(type.GetProperty("Status"));
    }

    [Theory]
    [InlineData(typeof(PutBusinessApplicationRequest))]
    [InlineData(typeof(SaveBusinessApplicationRequest))]
    [InlineData(typeof(PutOrganizationUnitTypeRequest))]
    [InlineData(typeof(PutOrganizationUnitRequest))]
    [InlineData(typeof(PutPositionRequest))]
    [InlineData(typeof(PutPositionLaborRoleModelRequest))]
    [InlineData(typeof(PutLaborRoleModelRequest))]
    [InlineData(typeof(PutAccountRequest))]
    [InlineData(typeof(PutTechnicalPlatformRequest))]
    [InlineData(typeof(PutAccessGovernancePolicyRequest))]
    [InlineData(typeof(PutSoDRuleRequest))]
    [InlineData(typeof(PutConnectorRequest))]
    [InlineData(typeof(PutTechnicalConnectionRequest))]
    [InlineData(typeof(PutCostCenterRequest))]
    [InlineData(typeof(PutBusinessProcessRequest))]
    public void BinaryConfiguredCatalogContractsOnlyAcceptActiveAndInactive(Type type)
    {
        var attribute = StatusValidation(type);

        Assert.NotNull(attribute);
        Assert.True(attribute.IsValid("Active"));
        Assert.True(attribute.IsValid("Inactive"));
        Assert.False(attribute.IsValid("Draft"));
        Assert.False(attribute.IsValid("Archived"));
        Assert.False(attribute.IsValid("Approved"));
        Assert.False(attribute.IsValid("Activo"));
    }

    [Fact]
    public void ServiceGuardsRejectResidualConfiguredStatuses()
    {
        TechnicalAccessConfiguredStatuses.EnsureValid("Active");
        TechnicalAccessConfiguredStatuses.EnsureValid("Activo");
        BusinessApplicationConfiguredStatuses.EnsureValid("Active");

        Assert.Throws<InvalidOperationException>(() => TechnicalAccessConfiguredStatuses.EnsureValid("Draft"));
        Assert.Throws<InvalidOperationException>(() => TechnicalAccessConfiguredStatuses.EnsureValid("Temporal"));
        Assert.Throws<InvalidOperationException>(() => BusinessApplicationConfiguredStatuses.EnsureValid("Approved"));
        Assert.Throws<InvalidOperationException>(() => BusinessApplicationConfiguredStatuses.EnsureValid("Archived"));
    }

    private static RegularExpressionAttribute? StatusValidation(Type type) =>
        type.GetProperty("Status")?.GetCustomAttribute<RegularExpressionAttribute>()
        ?? type.GetConstructors().SelectMany(constructor => constructor.GetParameters())
            .SingleOrDefault(parameter => parameter.Name == "Status")?.GetCustomAttribute<RegularExpressionAttribute>();
}
