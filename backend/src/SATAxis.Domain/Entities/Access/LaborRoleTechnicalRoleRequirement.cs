using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Rol técnico esperado para una persona por su rol laboral.
/// </summary>
public sealed class LaborRoleTechnicalRoleRequirement : BaseEntity
{
    /// <summary>
    /// Identificador asociado a LaborRole.
    /// </summary>
    public long LaborRoleId { get; set; }
    /// <summary>
    /// Identificador asociado a Role.
    /// </summary>
    public long TechnicalRoleId { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LaborRole? LaborRole { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalRole? TechnicalRole { get; private set; }
}
