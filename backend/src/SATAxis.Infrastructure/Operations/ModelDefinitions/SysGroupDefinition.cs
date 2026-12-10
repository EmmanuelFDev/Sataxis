using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

// Contrato de estado independiente del transporte HTTP y de sus metadatos.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record SysGroupDefinition(
    [property: JsonRequired] string Code,
    [property: JsonRequired] string Name,
    [property: JsonRequired] string Description,
    [property: JsonRequired] string GroupSource,
    [property: JsonRequired] string ExternalAccountName,
    [property: JsonRequired] bool IsActive,
    [property: JsonRequired] IReadOnlyCollection<Guid> SysRoleIds,
    [property: JsonRequired] byte[] SysRoleCollectionVersion,
    [property: JsonRequired] IReadOnlyCollection<Guid> SysUserIds,
    [property: JsonRequired] byte[] SysUserCollectionVersion)
{
    public static SysGroupDefinition From(PutSysGroupRequest value) => new(
        value.Code,
        value.Name,
        value.Description,
        value.GroupSource,
        value.ExternalAccountName,
        value.IsActive,
        value.SysRoleIds,
        value.SysRoleCollectionVersion,
        value.SysUserIds,
        value.SysUserCollectionVersion);

    public PutSysGroupRequest ToRequest(byte[] rowVersion) => new()
    {
        RowVersion = rowVersion.ToArray(),
        Code = Code,
        Name = Name,
        Description = Description,
        GroupSource = GroupSource,
        ExternalAccountName = ExternalAccountName,
        IsActive = IsActive,
        SysRoleIds = SysRoleIds,
        SysRoleCollectionVersion = SysRoleCollectionVersion,
        SysUserIds = SysUserIds,
        SysUserCollectionVersion = SysUserCollectionVersion
    };
}
