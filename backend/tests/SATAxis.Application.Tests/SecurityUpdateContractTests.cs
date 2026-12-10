using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed class SecurityUpdateContractTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"version\":2,\"permissions\":[]}")]
    [InlineData("{\"version\":2,\"permissions\":[{\"menuKey\":\"sysusers\",\"view\":true,\"create\":false,\"edit\":false,\"delete\":false}]}")]
    [InlineData("""{"version":3,"permissions":[{"menuKey":"access-change-approve","view":false,"create":false,"edit":false,"delete":false,"decide":true}]}""")]
    [InlineData("""{"version":3,"permissions":[{"menuKey":"access-change-tasks","view":true,"create":false,"edit":false,"delete":false,"dispatch":true,"retryDispatch":false,"withdraw":true}]}""")]
    public void AcceptsCompletePermissionDocuments(string value) => Assert.True(SysMenuPermissionsDocument.IsValid(value));

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("true")]
    [InlineData("{\"version\":2}")]
    [InlineData("{\"version\":\"2\",\"permissions\":[]}")]
    [InlineData("{\"version\":2,\"permissions\":{},\"other\":true}")]
    [InlineData("{\"version\":2,\"version\":1,\"permissions\":[]}")]
    [InlineData("{\"version\":2,\"permissions\":[],\"updatedAt\":\"ayer\"}")]
    [InlineData("{\"version\":2,\"permissions\":[{\"menuKey\":\"sysusers\",\"view\":\"true\"}]}")]
    [InlineData("{\"version\":2,\"permissions\":[{\"menuKey\":\"sysusers\",\"view\":true,\"create\":false,\"edit\":false,\"delete\":false},{\"menuKey\":\"SYSUSERS\",\"view\":false,\"create\":false,\"edit\":false,\"delete\":false}]}")]
    [InlineData("""{"version":3,"permissions":[{"menuKey":"access-change-approve","view":true,"create":false,"edit":false,"delete":false,"decide":false}]}""")]
    [InlineData("""{"version":3,"permissions":[{"menuKey":"access-change-tasks","view":false,"create":false,"edit":false,"delete":false,"dispatch":false,"retryDispatch":true,"withdraw":false}]}""")]
    [InlineData("""{"version":3,"permissions":[{"menuKey":"sysusers","view":true,"create":false,"edit":false,"delete":false,"decide":true}]}""")]
    [InlineData("""{"version":2,"permissions":[{"menuKey":"access-change-tasks","view":true,"create":false,"edit":false,"delete":false,"dispatch":true}]}""")]
    public void RejectsAmbiguousOrMalformedPermissionDocuments(string value) => Assert.False(SysMenuPermissionsDocument.IsValid(value));

    [Theory]
    [InlineData("isSystemRole")]
    [InlineData("isSystemGroup")]
    [InlineData("isDeleted")]
    [InlineData("sysRoles")]
    [InlineData("sysUsers")]
    [InlineData("rowVersion")]
    public void SecurityFlagsAndAssignmentsCannotEnterEitherProfile(string field)
    {
        var json = "{\"rowVersion\":\"AAAAAAAAAAE=\",\"changes\":{\"" + field + "\":null}}";
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PatchRequest<PutSysGroupRequest>>(json, Json));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<PatchRequest<PutSysRoleRequest>>(json, Json));
    }

    [Fact]
    public void RolePermissionDocumentIsReplacedAndValidatedWithoutMergingItsMembers()
    {
        var original = new PutSysRoleRequest { RowVersion = new byte[8], Code = "ROL", Name = "Rol", Description = "Conservar", IsActive = true,
            SysUserIds = [Guid.NewGuid()], SysGroupIds = [Guid.NewGuid()],
            SysUserCollectionVersion = new byte[32], SysGroupCollectionVersion = new byte[32] };
        var patch = JsonSerializer.Deserialize<PatchRequest<PutSysRoleRequest>>(
            "{\"rowVersion\":\"AAAAAAAAAAE=\",\"changes\":{\"isActive\":false,\"sysMenuPermissionsJson\":\"{\\\"version\\\":2,\\\"permissions\\\":[]}\"}}", Json)!;
        var merged = PartialUpdateContract<PutSysRoleRequest>.Apply(original, patch, Json);
        Assert.False(merged.IsActive);
        Assert.Equal(original.Name, merged.Name);
        Assert.Equal(original.Description, merged.Description);
        Assert.Equal(original.SysUserIds, merged.SysUserIds);
        Assert.Equal(original.SysGroupIds, merged.SysGroupIds);
        Assert.Equal(original.SysUserCollectionVersion, merged.SysUserCollectionVersion);
        Assert.Equal(original.SysGroupCollectionVersion, merged.SysGroupCollectionVersion);
        Assert.Equal("{\"version\":2,\"permissions\":[]}", merged.SysMenuPermissionsJson);
        Assert.True(original.IsActive);
        Assert.Equal(new[] { "isActive", "sysMenuPermissionsJson" }, patch.RequestedProperties);
        var invalid = JsonSerializer.Deserialize<PatchRequest<PutSysRoleRequest>>(
            "{\"rowVersion\":\"AAAAAAAAAAE=\",\"changes\":{\"sysMenuPermissionsJson\":\"[]\"}}", Json)!;
        Assert.Throws<ValidationException>(() => PartialUpdateContract<PutSysRoleRequest>.Apply(original, invalid, Json));
    }
}
