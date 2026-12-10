using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Vínculo que habilita uno o más roles laborales para una posición.
/// </summary>
public sealed class PositionLaborRole : PublicEntity
{
    /// <summary>
    /// Identificador asociado a Position.
    /// </summary>
    public long PositionId { get; set; }
    /// <summary>
    /// Identificador asociado a LaborRole.
    /// </summary>
    public long LaborRoleId { get; set; }
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Active";

    /// <summary>
    /// Posición para la que se define el rol laboral.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Position? Position { get; private set; }

    /// <summary>
    /// Rol laboral definido para la posición.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LaborRole? LaborRole { get; private set; }
}
