using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Concesión vigente de un Rol Laboral adicional a una Persona, opcionalmente contextualizada por su asignación organizativa.
/// </summary>
public sealed class PersonAdditionalLaborRoleAssignment : PublicEntity
{
    /// <summary>
    /// Identificador asociado a Person.
    /// </summary>
    public long PersonId { get; set; }
    /// <summary>
    /// Identificador asociado a LaborRole.
    /// </summary>
    public long LaborRoleId { get; set; }
    /// <summary>
    /// Identificador opcional asociado a PersonOrganizationalAssignment.
    /// </summary>
    public long? PersonOrganizationalAssignmentId { get; set; }
    /// <summary>
    /// Fecha y hora desde la que el registro es válido.
    /// </summary>
    public DateTimeOffset? ValidFrom { get; set; }
    /// <summary>
    /// Fecha y hora hasta la que el registro es válido.
    /// </summary>
    public DateTimeOffset? ValidTo { get; set; }
    /// <summary>
    /// Origen de la asignación adicional, por ejemplo manual o importada.
    /// </summary>
    public string AssignmentSource { get; set; } = "Manual";
    /// <summary>
    /// Identificador opcional asociado a SourceMatrixVersion.
    /// </summary>
    public long? SourceMatrixVersionId { get; set; }
    /// <summary>
    /// Motivo funcional por el que la Persona recibe el Rol Laboral adicional.
    /// </summary>
    public string AssignmentReason { get; set; } = string.Empty;
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Active";
    /// <summary>
    /// Notas adicionales asociadas a la entidad.
    /// </summary>
    public string Notes { get; set; } = string.Empty;

    /// <summary>
    /// Persona que recibe el rol laboral adicional.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? Person { get; private set; }

    /// <summary>
    /// Rol laboral concedido adicionalmente.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LaborRole? LaborRole { get; private set; }

    /// <summary>
    /// Asignación organizativa que contextualiza la concesión, cuando existe.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PersonOrganizationalAssignment? PersonOrganizationalAssignment { get; private set; }

    /// <summary>
    /// Versión de matriz que originó la concesión, cuando existe.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SecurityMatrixVersion? SourceMatrixVersion { get; private set; }
}
