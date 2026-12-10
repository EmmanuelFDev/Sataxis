using SATAxis.Domain.Common;

using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Asignación explícita y con vigencia de un Rol Agile a una Persona dentro de una estructura Agile concreta.
/// La asignación sólo es válida cuando existe la correspondiente configuración del Rol Agile en esa estructura.
/// </summary>
public sealed class PersonAgileRoleAssignment : PublicEntity
{
    /// <summary>
    /// Identificador asociado a Person.
    /// </summary>
    public long PersonId { get; set; }
    /// <summary>
    /// Número de empleado de la persona asignada.
    /// </summary>
    public string? EmployeeNumber { get; set; }
    /// <summary>
    /// Nombre visible de la persona asignada.
    /// </summary>
    public string? PersonDisplayName { get; set; }
    /// <summary>
    /// Identificador opcional asociado a Tribe.
    /// </summary>
    public long? TribeId { get; set; }
    /// <summary>
    /// Código asociado a Tribe.
    /// </summary>
    public string? TribeCode { get; set; }
    /// <summary>
    /// Nombre asociado a Tribe.
    /// </summary>
    public string? TribeName { get; set; }
    /// <summary>
    /// Identificador opcional asociado a Squad.
    /// </summary>
    public long? SquadId { get; set; }
    /// <summary>
    /// Código asociado a Squad.
    /// </summary>
    public string? SquadCode { get; set; }
    /// <summary>
    /// Nombre asociado a Squad.
    /// </summary>
    public string? SquadName { get; set; }
    /// <summary>
    /// Identificador opcional asociado a Chapter.
    /// </summary>
    public long? ChapterId { get; set; }
    /// <summary>
    /// Código asociado a Chapter.
    /// </summary>
    public string? ChapterCode { get; set; }
    /// <summary>
    /// Nombre asociado a Chapter.
    /// </summary>
    public string? ChapterName { get; set; }
    /// <summary>
    /// Identificador opcional asociado a Guild.
    /// </summary>
    public long? GuildId { get; set; }
    /// <summary>
    /// Código asociado a Guild.
    /// </summary>
    public string? GuildCode { get; set; }
    /// <summary>
    /// Nombre asociado a Guild.
    /// </summary>
    public string? GuildName { get; set; }
    /// <summary>Identificador del Rol Agile asignado a la Persona.</summary>
    public long AgileRoleId { get; set; }
    /// <summary>Código visible conservado para mostrar el Rol Agile asignado.</summary>
    public string? AgileRoleCode { get; set; }
    /// <summary>
    /// Nombre del rol ágil asignado.
    /// </summary>
    public string? AgileRoleName { get; set; }
    /// <summary>
    /// Fecha de inicio de la vigencia.
    /// </summary>
    public DateTimeOffset? StartDate { get; set; }
    /// <summary>
    /// Fecha de fin de la vigencia.
    /// </summary>
    public DateTimeOffset? EndDate { get; set; }
    public DateTimeOffset? RemovalRequestedAt { get; set; }
    public DateTimeOffset? RemovalCompletedAt { get; set; }
    public DateTimeOffset? RemovalFailedAt { get; set; }
    public string? RemovalReason { get; set; }
    public string? RemovalFailure { get; set; }
    /// <summary>Estado operativo y de retiro de la asignación.</summary>
    public string Status { get; set; } = "Activo";
    /// <summary>Tipo de la única estructura relacionada: Tribe, Squad, Chapter o Guild.</summary>
    public string StructureType { get; set; } = string.Empty;
    /// <summary>Modalidad de vigencia, por ejemplo Permanente, Temporal, Suplencia o Excepción.</summary>
    public string AssignmentMode { get; set; } = "Permanente";
    /// <summary>
    /// Identificador opcional del usuario que solicitó la asignación.
    /// </summary>
    public long? RequestedBySysUserId { get; set; }
    /// <summary>
    /// Identificador del elemento de la cola que gobierna la aplicación o el retiro de esta asignación.
    /// </summary>
    public long? ExecutionQueueItemId { get; set; }
    /// <summary>Cantidad de permisos derivados de las fuentes activas de la asignación.</summary>
    public int DerivedTechnicalPermissionCount { get; set; }
    /// <summary>
    /// Cantidad de Permisos Técnicos esperados por las fuentes efectivas de la asignación.
    /// </summary>
    public int ExpectedTechnicalPermissionCount { get; set; }
    /// <summary>
    /// Cantidad de Permisos Técnicos detectados que ninguna fuente efectiva justifica.
    /// </summary>
    public int UnexpectedTechnicalPermissionCount { get; set; }
    /// <summary>
    /// Cantidad de conflictos de segregación de funciones detectados.
    /// </summary>
    public int SoDConflictCount { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? Person { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgileRole? AgileRole { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgileTribe? Tribe { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgileSquad? Squad { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgileChapter? Chapter { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AgileGuild? Guild { get; private set; }

    [JsonIgnore]
    public ExecutionQueueItem? ExecutionQueueItem { get; private set; }

    [JsonIgnore]
    public SysUser? RequestedBySysUser { get; private set; }
}
