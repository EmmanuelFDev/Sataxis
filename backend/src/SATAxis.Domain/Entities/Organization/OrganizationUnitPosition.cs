using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Par único que habilita por existencia una Posición global dentro de una Unidad Organizativa, sin estado ni vigencia propios.
/// </summary>
public sealed class OrganizationUnitPosition : PublicEntity
{
    /// <summary>
    /// Identificador asociado a OrganizationUnit.
    /// </summary>
    public long OrganizationUnitId { get; set; }
    /// <summary>
    /// Identificador asociado a Position.
    /// </summary>
    public long PositionId { get; set; }

    /// <summary>
    /// Unidad organizativa del par habilitado.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OrganizationUnit? OrganizationUnit { get; private set; }

    /// <summary>
    /// Posición del par habilitado.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Position? Position { get; private set; }

    /// <summary>
    /// Asignaciones de personas realizadas sobre el par Unidad-Posición.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<PersonOrganizationalAssignment>? PersonOrganizationalAssignments { get; private set; }

    /// <summary>
    /// Roles laborales contextuales definidos sobre el par Unidad-Posición.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<OrganizationUnitPositionLaborRole>? LaborRoleAssignments { get; private set; }
}
