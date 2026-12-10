using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutSysRoleRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required(ErrorMessage = "El código es obligatorio."), MaxLength(128)]
    public string Code { get; init; } = string.Empty;
    [JsonRequired, Required(ErrorMessage = "El nombre es obligatorio."), MaxLength(256)]
    public string Name { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true)]
    public string Description { get; init; } = string.Empty;
    [JsonRequired, Required]
    public string SysMenuPermissionsJson { get; init; } = "{}";
    public IReadOnlyCollection<string>? ResourcePermissionKeys { get; init; }
    [JsonRequired]
    public bool IsActive { get; init; }
    [JsonRequired, Required(ErrorMessage = "Debe indicar la selección completa de Usuarios.")]
    public IReadOnlyCollection<Guid> SysUserIds { get; init; } = [];
    [JsonRequired, Required(ErrorMessage = "Debe indicar la selección completa de Grupos.")]
    public IReadOnlyCollection<Guid> SysGroupIds { get; init; } = [];
    [JsonRequired, Required(ErrorMessage = "Debe indicar la versión de la colección de Usuarios."),
        MinLength(32, ErrorMessage = "La versión de Usuarios debe tener 32 bytes."),
        MaxLength(32, ErrorMessage = "La versión de Usuarios debe tener 32 bytes.")]
    public byte[] SysUserCollectionVersion { get; init; } = [];
    [JsonRequired, Required(ErrorMessage = "Debe indicar la versión de la colección de Grupos."),
        MinLength(32, ErrorMessage = "La versión de Grupos debe tener 32 bytes."),
        MaxLength(32, ErrorMessage = "La versión de Grupos debe tener 32 bytes.")]
    public byte[] SysGroupCollectionVersion { get; init; } = [];

    public SaveSysRoleRequest ToSaveRequest() => new(Code, Name, Description, SysMenuPermissionsJson, IsActive)
        { SysUserIds = SysUserIds, SysGroupIds = SysGroupIds, OperationReason = OperationReason, ResourcePermissionKeys = ResourcePermissionKeys };

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!SysMenuPermissionsDocument.IsValid(SysMenuPermissionsJson))
            yield return new ValidationResult("La matriz de permisos del menú no tiene un formato válido.", [nameof(SysMenuPermissionsJson)]);
    }

    public static PutSysRoleRequest From(SysRoleResponse value) => new()
    {
        RowVersion = value.RowVersion.ToArray(), Code = value.Code, Name = value.Name,
        Description = value.Description, SysMenuPermissionsJson = value.SysMenuPermissionsJson, IsActive = value.IsActive,
        ResourcePermissionKeys = value.ResourcePermissionKeys,
        SysUserIds = value.SysUserIds.ToArray(), SysGroupIds = value.SysGroupIds.ToArray(),
        SysUserCollectionVersion = value.SysUserCollectionVersion.ToArray(), SysGroupCollectionVersion = value.SysGroupCollectionVersion.ToArray()
    };
}
