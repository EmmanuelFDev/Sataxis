using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Rol de acceso del Sistema otorgado a través de un Grupo de acceso del Sistema.
/// </summary>
public sealed class SysGroupRole : BaseEntity
{
    /// <summary>
    /// Identificador asociado a SysGroup.
    /// </summary>
    public long SysGroupId { get; set; }
    /// <summary>
    /// Identificador asociado a SysRole.
    /// </summary>
    public long SysRoleId { get; set; }
    /// <summary>
    /// Indica si la asignación es obligatoria y administrada por el sistema.
    /// </summary>
    public bool IsSystemAssignment { get; set; }

    /// <summary>
    /// Grupo de acceso del Sistema que concede el Rol.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SysGroup? SysGroup { get; private set; }

    /// <summary>
    /// Rol de acceso del Sistema concedido mediante el Grupo.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SysRole? SysRole { get; private set; }
}
