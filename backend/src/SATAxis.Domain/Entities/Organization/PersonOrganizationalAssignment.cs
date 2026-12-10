using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Historial vigente de la asignación de una persona a un par Unidad-Posición, con marca principal.
/// </summary>
public sealed class PersonOrganizationalAssignment : PublicEntity
{
    /// <summary>
    /// Identificador asociado a Person.
    /// </summary>
    public long PersonId { get; set; }
    /// <summary>
    /// Identificador asociado a OrganizationUnitPosition.
    /// </summary>
    public long OrganizationUnitPositionId { get; set; }
    /// <summary>
    /// Indica si se cumple la condición Primary.
    /// </summary>
    public bool IsPrimary { get; set; }
    /// <summary>
    /// Fecha y hora desde la que el registro es válido.
    /// </summary>
    public DateTimeOffset ValidFrom { get; set; }
    /// <summary>
    /// Fecha y hora hasta la que el registro es válido.
    /// </summary>
    public DateTimeOffset? ValidTo { get; set; }
    /// <summary>
    /// Origen de la asignación organizativa, por ejemplo manual o importada.
    /// </summary>
    public string AssignmentSource { get; set; } = "Manual";
    /// <summary>
    /// Identificador opcional asociado a SourceMatrixVersion.
    /// </summary>
    public long? SourceMatrixVersionId { get; set; }
    /// <summary>
    /// Causa del cierre anticipado. Es nula cuando el período vence naturalmente.
    /// </summary>
    public string? ClosureReason { get; set; }

    /// <summary>Período original cuyas autorizaciones adicionales todavía vigentes continúan al retornar.</summary>
    public long? ContinuationOfAssignmentId { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PersonOrganizationalAssignment? ContinuationOfAssignment { get; private set; }

    /// <summary>
    /// Persona asignada.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? Person { get; private set; }

    /// <summary>
    /// Par Unidad-Posición al que se asignó la persona.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OrganizationUnitPosition? OrganizationUnitPosition { get; private set; }

    /// <summary>
    /// Versión de matriz que originó la asignación, cuando existe.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SecurityMatrixVersion? SourceMatrixVersion { get; private set; }

    /// <summary>
    /// Roles laborales adicionales contextualizados por esta asignación.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<PersonAdditionalLaborRoleAssignment>? AdditionalLaborRoleAssignments { get; private set; }
}
