using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutSysGroupRequest : PutRequest
{
    [JsonRequired, Required(ErrorMessage = "El código es obligatorio."), MaxLength(128)]
    public string Code { get; init; } = string.Empty;
    [JsonRequired, Required(ErrorMessage = "El nombre es obligatorio."), MaxLength(256)]
    public string Name { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true)]
    public string Description { get; init; } = string.Empty;
    [JsonRequired, Required, MaxLength(64)]
    public string GroupSource { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true), MaxLength(512)]
    public string ExternalAccountName { get; init; } = string.Empty;
    [JsonRequired]
    public bool IsActive { get; init; }

    [JsonRequired, Required(ErrorMessage = "Debe indicar la selección completa de Roles.")]
    public IReadOnlyCollection<Guid> SysRoleIds { get; init; } = [];
    [JsonRequired, Required(ErrorMessage = "Debe indicar la versión de la colección de Roles."),
        MinLength(32, ErrorMessage = "La versión de la colección de Roles debe tener 32 bytes."),
        MaxLength(32, ErrorMessage = "La versión de la colección de Roles debe tener 32 bytes.")]
    public byte[] SysRoleCollectionVersion { get; init; } = [];
    [JsonRequired, Required(ErrorMessage = "Debe indicar la selección completa de Usuarios.")]
    public IReadOnlyCollection<Guid> SysUserIds { get; init; } = [];
    [JsonRequired, Required(ErrorMessage = "Debe indicar la versión de la colección de Usuarios."),
        MinLength(32, ErrorMessage = "La versión de Usuarios debe tener 32 bytes."),
        MaxLength(32, ErrorMessage = "La versión de Usuarios debe tener 32 bytes.")]
    public byte[] SysUserCollectionVersion { get; init; } = [];

    public SaveSysGroupRequest ToSaveRequest() => new(Code, Name, Description, GroupSource,
        ExternalAccountName, IsActive) { SysRoleIds = SysRoleIds, SysUserIds = SysUserIds, OperationReason = OperationReason };

    public static PutSysGroupRequest From(SysGroupResponse value) => new()
    {
        RowVersion = value.RowVersion.ToArray(), Code = value.Code, Name = value.Name,
        Description = value.Description, GroupSource = value.GroupSource, ExternalAccountName = value.ExternalAccountName, IsActive = value.IsActive,
        SysRoleIds = value.SysRoleIds.ToArray(), SysRoleCollectionVersion = value.SysRoleCollectionVersion.ToArray(),
        SysUserIds = value.SysUserIds.ToArray(), SysUserCollectionVersion = value.SysUserCollectionVersion.ToArray()
    };
}
