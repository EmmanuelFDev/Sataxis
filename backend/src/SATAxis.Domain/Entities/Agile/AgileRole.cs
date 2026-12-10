using SATAxis.Domain.Common;

using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Rol Agile reutilizable que describe una función organizativa y su vigencia.
/// Su composición técnica se define por separado para cada estructura Agile.
/// </summary>
public sealed class AgileRole : PublicEntity
{
    /// <summary>
    /// Código interno único con el que se identifica el Rol Agile.
    /// </summary>
    public string Code { get; set; } = string.Empty;
    /// <summary>
    /// Nombre visible del Rol Agile.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>
    /// Función y responsabilidades organizativas que representa el Rol Agile.
    /// </summary>
    public string? Description { get; set; }
    /// <summary>
    /// Estado operativo del Rol Agile, independiente de su configuración en cada estructura.
    /// </summary>
    public string Status { get; set; } = "Activo";
    /// <summary>
    /// Fecha desde la que el Rol Agile puede utilizarse en asignaciones.
    /// </summary>
    public DateTimeOffset? ValidFrom { get; set; }
    /// <summary>
    /// Fecha hasta la que el Rol Agile puede utilizarse en asignaciones; null indica vigencia sin fin definido.
    /// </summary>
    public DateTimeOffset? ValidTo { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<AgileStructureRoleConfiguration>? StructureConfigurations { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<PersonAgileRoleAssignment>? PersonAssignments { get; private set; }
}
