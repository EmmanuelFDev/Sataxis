using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

// Contrato de estado independiente del transporte HTTP y de sus metadatos.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record SysUserDefinition(
    [property: JsonRequired] string Username,
    [property: JsonRequired] string Email,
    [property: JsonRequired] string DisplayName,
    [property: JsonRequired] bool IsActive,
    [property: JsonRequired] Guid? PersonId,
    [property: JsonRequired] IReadOnlyCollection<Guid> SysGroupIds,
    [property: JsonRequired] IReadOnlyCollection<Guid> SysRoleIds,
    [property: JsonRequired] byte[] SysGroupCollectionVersion,
    [property: JsonRequired] byte[] SysRoleCollectionVersion)
{
    public static SysUserDefinition From(PutSysUserRequest value) => new(
        value.Username,
        value.Email,
        value.DisplayName,
        value.IsActive,
        value.PersonId,
        value.SysGroupIds,
        value.SysRoleIds,
        value.SysGroupCollectionVersion,
        value.SysRoleCollectionVersion);

    public PutSysUserRequest ToRequest(byte[] rowVersion) => new()
    {
        RowVersion = rowVersion.ToArray(),
        Username = Username,
        Email = Email,
        DisplayName = DisplayName,
        IsActive = IsActive,
        PersonId = PersonId,
        SysGroupIds = SysGroupIds,
        SysRoleIds = SysRoleIds,
        SysGroupCollectionVersion = SysGroupCollectionVersion,
        SysRoleCollectionVersion = SysRoleCollectionVersion
    };
}
