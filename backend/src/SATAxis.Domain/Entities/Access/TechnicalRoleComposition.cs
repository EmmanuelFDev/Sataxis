using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Relación por la cual un rol técnico receptor obtiene capacidades de un rol técnico aportante.
/// </summary>
public sealed class TechnicalRoleComposition
{
    /// <summary>
    /// Identificador numérico interno de la entidad.
    /// </summary>
    public long Id { get; set; }

    /// <summary>
    /// Identificador del rol técnico receptor de las capacidades.
    /// </summary>
    public long ReceivingTechnicalRoleId { get; set; }
    /// <summary>
    /// Identificador del rol técnico que aporta las capacidades.
    /// </summary>
    public long ContributingTechnicalRoleId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalRole? ReceivingTechnicalRole { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalRole? ContributingTechnicalRole { get; private set; }
}
