using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Grupo de acceso del Sistema que reúne Usuarios y Roles de acceso del Sistema.
/// </summary>
public sealed class SysGroup : PublicEntity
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
    /// Valor almacenado en GroupSource.
    /// </summary>
    public string GroupSource { get; set; } = SysGroupSources.Internal;
    /// <summary>
    /// Valor almacenado en ExternalAccountName.
    /// </summary>
    public string ExternalAccountName { get; set; } = string.Empty;
    /// <summary>
    /// Indica si se cumple la condición Active.
    /// </summary>
    public bool IsActive { get; set; } = true;

    public bool CreationPending { get; set; }

    /// <summary>
    /// Membresías persistidas de Usuarios en este Grupo de acceso.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<SysUserGroup>? UserGroups { get; private set; }

    /// <summary>
    /// Roles de acceso del Sistema asignados mediante este Grupo.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<SysGroupRole>? GroupRoles { get; private set; }
}
