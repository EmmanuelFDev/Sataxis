using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Asignación directa de un Rol de acceso del Sistema a un Usuario del Sistema.
/// </summary>
public sealed class SysUserRole : BaseEntity
{
    /// <summary>
    /// Identificador asociado a SysUser.
    /// </summary>
    public long SysUserId { get; set; }
    /// <summary>
    /// Identificador asociado a SysRole.
    /// </summary>
    public long SysRoleId { get; set; }
    /// <summary>
    /// Indica si la asignación es obligatoria y administrada por el sistema.
    /// </summary>
    public bool IsSystemAssignment { get; set; }

    /// <summary>
    /// Usuario del Sistema que recibe la asignación directa.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SysUser? SysUser { get; private set; }

    /// <summary>
    /// Rol de acceso del Sistema asignado directamente.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SysRole? SysRole { get; private set; }
}
