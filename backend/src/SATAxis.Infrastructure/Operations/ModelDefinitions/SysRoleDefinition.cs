using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

// Contrato de estado independiente del transporte HTTP y de sus metadatos.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record SysRoleDefinition(
    [property: JsonRequired] string Code,
    [property: JsonRequired] string Name,
    [property: JsonRequired] string Description,
    [property: JsonRequired] string SysMenuPermissionsJson,
    [property: JsonRequired] bool IsActive,
    [property: JsonRequired] IReadOnlyCollection<Guid> SysUserIds,
    [property: JsonRequired] IReadOnlyCollection<Guid> SysGroupIds,
    [property: JsonRequired] byte[] SysUserCollectionVersion,
    [property: JsonRequired] byte[] SysGroupCollectionVersion)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyCollection<string>? ResourcePermissionKeys { get; init; }

    public static SysRoleDefinition From(PutSysRoleRequest value) => new(
        value.Code,
        value.Name,
        value.Description,
        value.SysMenuPermissionsJson,
        value.IsActive,
        value.SysUserIds,
        value.SysGroupIds,
        value.SysUserCollectionVersion,
        value.SysGroupCollectionVersion) { ResourcePermissionKeys = value.ResourcePermissionKeys };

    public PutSysRoleRequest ToRequest(byte[] rowVersion) => new()
    {
        RowVersion = rowVersion.ToArray(),
        Code = Code,
        Name = Name,
        Description = Description,
        SysMenuPermissionsJson = SysMenuPermissionsJson,
        ResourcePermissionKeys = ResourcePermissionKeys,
        IsActive = IsActive,
        SysUserIds = SysUserIds,
        SysGroupIds = SysGroupIds,
        SysUserCollectionVersion = SysUserCollectionVersion,
        SysGroupCollectionVersion = SysGroupCollectionVersion
    };
}
