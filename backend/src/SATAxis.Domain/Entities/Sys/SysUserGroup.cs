using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Membresía de un usuario en un grupo de acceso interno.
/// </summary>
public sealed class SysUserGroup : BaseEntity
{
    /// <summary>
    /// Identificador asociado a SysUser.
    /// </summary>
    public long SysUserId { get; set; }
    /// <summary>
    /// Identificador asociado a SysGroup.
    /// </summary>
    public long SysGroupId { get; set; }
    /// <summary>
    /// Origen de los datos de la entidad.
    /// </summary>
    public string Source { get; set; } = SysGroupSources.Internal;

    /// <summary>
    /// Usuario del Sistema que integra el Grupo de acceso.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SysUser? SysUser { get; private set; }

    /// <summary>
    /// Grupo de acceso del Sistema al que pertenece el Usuario.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SysGroup? SysGroup { get; private set; }
}
