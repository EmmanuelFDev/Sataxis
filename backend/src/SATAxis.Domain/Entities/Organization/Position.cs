using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Cargo global reutilizable, sin incluir sucursal ni otra ubicación.
/// </summary>
public sealed class Position : PublicEntity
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
    /// Valor almacenado en Criticality.
    /// </summary>
    public string Criticality { get; set; } = "Medium";
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Active";

    [JsonIgnore]
    public long? ResponsiblePersonId { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? ResponsiblePerson { get; private set; }

    /// <summary>
    /// Unidades organizativas en las que está habilitada la posición.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<OrganizationUnitPosition>? OrganizationUnitPositions { get; private set; }

    /// <summary>
    /// Roles laborales generales definidos para la posición.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<PositionLaborRole>? PositionLaborRoles { get; private set; }
}
