using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Rol laboral formal que agrupa responsabilidades y accesos esperados.
/// </summary>
public sealed class LaborRole : PublicEntity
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

    /// <summary>
    /// Definiciones generales del rol laboral sobre posiciones.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<PositionLaborRole>? PositionLaborRoles { get; private set; }

    /// <summary>
    /// Definiciones contextuales del rol laboral sobre pares Unidad-Posición.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<OrganizationUnitPositionLaborRole>? OrganizationUnitPositionLaborRoles { get; private set; }

    /// <summary>
    /// Concesiones adicionales del rol laboral realizadas directamente a personas.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<PersonAdditionalLaborRoleAssignment>? AdditionalLaborRoleAssignments { get; private set; }

    /// <summary>
    /// Requisitos de roles técnicos definidos por el rol laboral.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<LaborRoleTechnicalRoleRequirement>? TechnicalRoleRequirements { get; private set; }

    /// <summary>
    /// Requisitos de permisos técnicos definidos por el rol laboral.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<LaborRoleTechnicalPermissionRequirement>? TechnicalPermissionRequirements { get; private set; }
}
