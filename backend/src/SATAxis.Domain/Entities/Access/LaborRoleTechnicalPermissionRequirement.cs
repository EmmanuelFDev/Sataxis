using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Permiso esperado para una persona por su rol laboral.
/// </summary>
public sealed class LaborRoleTechnicalPermissionRequirement : BaseEntity
{
    /// <summary>
    /// Identificador asociado a LaborRole.
    /// </summary>
    public long LaborRoleId { get; set; }
    /// <summary>
    /// Identificador asociado a TechnicalPermission.
    /// </summary>
    public long TechnicalPermissionId { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LaborRole? LaborRole { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalPermission? TechnicalPermission { get; private set; }
}
