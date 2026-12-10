using SATAxis.Domain.Common;

using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Equipo ágil operativo perteneciente obligatoriamente a una tribu.
/// </summary>
public sealed class AgileSquad : PublicEntity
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
    /// Identificador asociado a Tribe.
    /// </summary>
    public long TribeId { get; set; }
    /// <summary>
    /// Código asociado a Tribe.
    /// </summary>
    public string? TribeCode { get; set; }
    /// <summary>
    /// Nombre asociado a Tribe.
    /// </summary>
    public string? TribeName { get; set; }
    /// <summary>
    /// Identificador opcional asociado a ProductOwnerPerson.
    /// </summary>
    public long? ProductOwnerPersonId { get; set; }
    /// <summary>
    /// Nombre visible de la Persona que cumple el rol de Product Owner.
    /// </summary>
    public string? ProductOwnerDisplayName { get; set; }
    /// <summary>
    /// Identificador opcional asociado a TechnicalLeadPerson.
    /// </summary>
    public long? TechnicalLeadPersonId { get; set; }
    /// <summary>
    /// Nombre visible de la Persona que cumple el rol de Technical Lead.
    /// </summary>
    public string? TechnicalLeadDisplayName { get; set; }
    /// <summary>
    /// Identificador opcional de la persona propietaria funcional.
    /// </summary>
    public long? FunctionalOwnerPersonId { get; set; }
    /// <summary>
    /// Nombre visible de la Persona responsable funcional del Squad.
    /// </summary>
    public string? FunctionalOwnerDisplayName { get; set; }
    /// <summary>
    /// Valor almacenado en Objective.
    /// </summary>
    public string? Objective { get; set; }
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
    public AgileTribe? Tribe { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? ProductOwnerPerson { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? TechnicalLeadPerson { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? FunctionalOwnerPerson { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<AgileStructureRoleConfiguration>? RoleConfigurations { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<PersonAgileRoleAssignment>? PersonRoleAssignments { get; private set; }
}
