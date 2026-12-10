using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using SATAxis.Api.Controllers;
using SATAxis.Application.Common;
using SATAxis.Application.TechnicalAccess;

namespace SATAxis.Application.Tests;

public sealed class TechnicalPutContractTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    [Theory]
    [InlineData(typeof(PutTechnicalRoleRequest))]
    [InlineData(typeof(PutTechnicalPermissionRequest))]
    public void EachEntityDeclaresOwnBusinessFieldsAndRequiresCompletePut(Type type)
    {
        Assert.Equal(typeof(PutRequest), type.BaseType);
        Assert.True(type.IsSealed);
        Assert.NotEmpty(type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize("{\"rowVersion\":\"AAAAAAAAAAA=\"}", type, Json));
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            Assert.NotNull(property.GetCustomAttribute<System.Text.Json.Serialization.JsonRequiredAttribute>());
    }

    [Fact]
    public void TechnicalCompositionAndResourceIdentityHaveOneWriteAuthority()
    {
        Assert.NotNull(typeof(PutTechnicalRoleRequest).GetProperty(nameof(PutTechnicalRoleRequest.TechnicalPermissionIds)));
        Assert.Null(typeof(PutTechnicalPermissionRequest).GetProperty("TechnicalRoleIds"));
        Assert.Null(typeof(SaveTechnicalPermissionModelRequest).GetProperty("TechnicalRoleIds"));
        Assert.Null(typeof(SaveTechnicalRoleModelRequest).GetProperty("IncludedRoleIds"));
        Assert.NotNull(typeof(SaveTechnicalRoleModelRequest).GetProperty(nameof(SaveTechnicalRoleModelRequest.RoleRelations)));
        Assert.Null(typeof(PutTechnicalRoleRequest).GetProperty("TechnicalPlatformId"));
        Assert.Null(typeof(PutTechnicalPermissionRequest).GetProperty("TechnicalPlatformId"));
        Assert.NotNull(typeof(TechnicalRoleModelReadModel).GetProperty(nameof(TechnicalRoleModelReadModel.TechnicalPlatformId)));
        Assert.NotNull(typeof(TechnicalPermissionModelReadModel).GetProperty(nameof(TechnicalPermissionModelReadModel.TechnicalPlatformId)));

        Assert.NotNull(typeof(PutTechnicalRoleRequest).GetProperty(nameof(PutTechnicalRoleRequest.TechnicalAccessResourceId)));
        Assert.NotNull(typeof(PutTechnicalPermissionRequest).GetProperty(nameof(PutTechnicalPermissionRequest.TechnicalAccessResourceId)));
        Assert.Null(typeof(PutTechnicalRoleResourceRequest).GetProperty("Id"));
        Assert.Null(typeof(PutTechnicalPermissionResourceRequest).GetProperty("Id"));
        Assert.Equal(typeof(PutTechnicalRoleResourceRequest), typeof(SaveTechnicalRoleModelRequest).GetProperty(nameof(SaveTechnicalRoleModelRequest.Resource))!.PropertyType);
        Assert.Equal(typeof(PutTechnicalPermissionResourceRequest), typeof(SaveTechnicalPermissionModelRequest).GetProperty(nameof(SaveTechnicalPermissionModelRequest.Resource))!.PropertyType);
        Assert.NotEqual(typeof(SaveTechnicalRoleModelRequest).GetProperty(nameof(SaveTechnicalRoleModelRequest.Resource))!.PropertyType,
            typeof(SaveTechnicalPermissionModelRequest).GetProperty(nameof(SaveTechnicalPermissionModelRequest.Resource))!.PropertyType);
    }

    [Theory]
    [InlineData(typeof(TechnicalRolesController), "Put", typeof(PutTechnicalRoleRequest))]
    [InlineData(typeof(TechnicalPermissionsController), "Put", typeof(PutTechnicalPermissionRequest))]
    [InlineData(typeof(TechnicalAccessModelsController), "UpdateTechnicalRole", typeof(PutTechnicalRoleRequest))]
    [InlineData(typeof(TechnicalAccessModelsController), "UpdateTechnicalPermission", typeof(PutTechnicalPermissionRequest))]
    public void PublicWritesUseOwnPutAndProtectLegacyOverrides(Type controller, string action, Type dto)
    {
        var method = controller.GetMethod(action)!;
        Assert.Contains(method.GetParameters(), parameter => parameter.ParameterType == dto);
        Assert.NotNull(method.GetCustomAttribute<HttpPutAttribute>());
        if (action == "Put")
        {
            Assert.NotNull(method.GetCustomAttribute<HttpPostAttribute>());
            Assert.NotNull(controller.GetMethod("Update")!.GetCustomAttribute<NonActionAttribute>());
            Assert.NotNull(controller.GetMethod("UpdateViaPost")!.GetCustomAttribute<NonActionAttribute>());
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PatchRejectsReadOnlyFieldsAndValidatesNestedFinalState(bool role)
    {
        var put = role ? (PutRequest)new PutTechnicalRoleRequest { RowVersion = new byte[8], Code = "R", Name = "Rol",
            BusinessApplicationId = Guid.NewGuid(), ConnectorId = Guid.NewGuid(), Criticality = "Medium", Status = "Active",
            MaterializationMode = "LogicalContainer", DefaultTargetScope = "ContentsOnly" }
            : new PutTechnicalPermissionRequest { RowVersion = new byte[8], Code = "P", Name = "Permiso",
                BusinessApplicationId = Guid.NewGuid(), ConnectorId = Guid.NewGuid(), Action = "AdGroupMembership", Criticality = "Medium", Status = "Active" };
        var json = JsonSerializer.SerializeToNode(put, put.GetType(), Json)!.AsObject();
        var invalid = json.DeepClone().AsObject();
        invalid["impactedPeople"] = 1;
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(invalid.ToJsonString(), put.GetType(), Json));
        var changes = new JsonObject { ["operations"] = new JsonArray(new JsonObject { ["effectiveExecutionMode"] = "Automatic" }) };
        var envelope = JsonSerializer.SerializeToElement(new { rowVersion = new byte[8], changes }, Json);
        if (role)
            Assert.Throws<JsonException>(() => PartialUpdateContract<PutTechnicalRoleRequest>.Apply((PutTechnicalRoleRequest)put,
                PartialUpdateContract<PutTechnicalRoleRequest>.Read(envelope, Json), Json));
        else
            Assert.Throws<JsonException>(() => PartialUpdateContract<PutTechnicalPermissionRequest>.Apply((PutTechnicalPermissionRequest)put,
                PartialUpdateContract<PutTechnicalPermissionRequest>.Read(envelope, Json), Json));
        changes = new JsonObject { ["connectorId"] = Guid.Empty };
        envelope = JsonSerializer.SerializeToElement(new { rowVersion = new byte[8], changes }, Json);
        if (role)
            Assert.Throws<ValidationException>(() => PartialUpdateContract<PutTechnicalRoleRequest>.Apply((PutTechnicalRoleRequest)put,
                PartialUpdateContract<PutTechnicalRoleRequest>.Read(envelope, Json), Json));
        else
            Assert.Throws<ValidationException>(() => PartialUpdateContract<PutTechnicalPermissionRequest>.Apply((PutTechnicalPermissionRequest)put,
                PartialUpdateContract<PutTechnicalPermissionRequest>.Read(envelope, Json), Json));
    }
}
