using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Rol laboral contextual para un par exacto Unidad-Posición, sin herencia a descendientes.
/// </summary>
public sealed class OrganizationUnitPositionLaborRole : BaseEntity
{
    /// <summary>
    /// Identificador asociado a OrganizationUnitPosition.
    /// </summary>
    public long OrganizationUnitPositionId { get; set; }
    /// <summary>
    /// Identificador asociado a LaborRole.
    /// </summary>
    public long LaborRoleId { get; set; }
    /// <summary>
    /// Fecha y hora desde la que el registro es válido.
    /// </summary>
    public DateTimeOffset? ValidFrom { get; set; }
    /// <summary>
    /// Fecha y hora hasta la que el registro es válido.
    /// </summary>
    public DateTimeOffset? ValidTo { get; set; }
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Active";

    /// <summary>
    /// Par Unidad-Posición para el que se define el rol laboral contextual.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OrganizationUnitPosition? OrganizationUnitPosition { get; private set; }

    /// <summary>
    /// Rol laboral contextual definido para el par Unidad-Posición.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LaborRole? LaborRole { get; private set; }
}
