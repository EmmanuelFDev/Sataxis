using SATAxis.Domain.Common;

using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Agrupación ágil de alto nivel vinculada con uno o más Procesos de Negocio.
/// </summary>
public sealed class AgileTribe : PublicEntity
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
    public string? Description { get; set; }
    /// <summary>
    /// Identificador opcional asociado a TribeOwnerPerson.
    /// </summary>
    public long? TribeOwnerPersonId { get; set; }
    /// <summary>
    /// Nombre visible de la Persona que cumple el rol de Tribe Owner.
    /// </summary>
    public string? TribeOwnerDisplayName { get; set; }
    /// <summary>
    /// Identificador opcional asociado a SponsorOrganizationUnit.
    /// </summary>
    public long? SponsorOrganizationUnitId { get; set; }
    /// <summary>
    /// Nombre asociado a SponsorOrganizationUnit.
    /// </summary>
    public string? SponsorOrganizationUnitName { get; set; }
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Activo";
    /// <summary>
    /// Fecha de inicio de la vigencia.
    /// </summary>
    public DateTimeOffset? StartDate { get; set; }
    /// <summary>
    /// Fecha de fin de la vigencia.
    /// </summary>
    public DateTimeOffset? EndDate { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? TribeOwnerPerson { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OrganizationUnit? SponsorOrganizationUnit { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<AgileSquad>? Squads { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<AgileStructureRoleConfiguration>? RoleConfigurations { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<PersonAgileRoleAssignment>? PersonRoleAssignments { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<AgileTribeBusinessProcess>? BusinessProcessLinks { get; private set; }
}
