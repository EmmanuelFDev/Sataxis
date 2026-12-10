using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Relación que incorpora un rol técnico existente a la composición contextual
/// de una relación Rol Agile–estructura.
/// </summary>
public sealed class AgileStructureRoleTechnicalRole
{
    /// <summary>
    /// Identificador numérico interno de la entidad.
    /// </summary>
    public long Id { get; set; }
    /// <summary>Identificador de la configuración contextual propietaria de esta composición.</summary>
    public long AgileStructureRoleConfigurationId { get; set; }
    /// <summary>Identificador del rol técnico incorporado a la configuración.</summary>
    public long TechnicalRoleId { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgileStructureRoleConfiguration? AgileStructureRoleConfiguration { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalRole? TechnicalRole { get; private set; }
}
