using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations.Schema;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Rol de acceso del Sistema usado para autorizar capacidades internas de SATAxis.
/// </summary>
public sealed class SysRole : PublicEntity
{
    /// <summary>
    /// Código que identifica la entidad dentro de su ámbito funcional.
    /// </summary>
    public string Code { get; set; } = string.Empty;
    /// <summary>
    /// Nombre de la entidad.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>
    /// Descripción funcional de la entidad.
    /// </summary>
    public string Description { get; set; } = string.Empty;
    /// <summary>
    /// Representación JSON de MenuPermissions.
    /// </summary>
    public string SysMenuPermissionsJson { get; set; } = "{}";
    /// <summary>
    /// Indica si se cumple la condición SystemRole.
    /// </summary>
    public bool IsSystemRole { get; set; }
    /// <summary>
    /// Indica si se cumple la condición Active.
    /// </summary>
    public bool IsActive { get; set; } = true;

    public bool CreationPending { get; set; }

    [NotMapped, JsonIgnore]
    public IReadOnlyCollection<string> TaskPermissionKeys { get; set; } = [];

    /// <summary>
    /// Asignaciones directas de este Rol a Usuarios del Sistema.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<SysUserRole>? UserRoles { get; private set; }

    /// <summary>
    /// Asignaciones de este Rol mediante Grupos de acceso del Sistema.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<SysGroupRole>? GroupRoles { get; private set; }
}
