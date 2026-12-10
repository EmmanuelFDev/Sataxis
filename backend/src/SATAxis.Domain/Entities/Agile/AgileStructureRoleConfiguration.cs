using SATAxis.Domain.Common;

using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Configuración contextual que relaciona un Rol Agile reutilizable con una estructura Agile concreta.
/// Define vigencia y composición técnica, pero no asigna el rol a una Persona por sí misma.
/// </summary>
public sealed class AgileStructureRoleConfiguration : PublicEntity
{
    /// <summary>
    /// Tipo de estructura relacionada: Tribe, Squad, Chapter o Guild.
    /// </summary>
    public string StructureType { get; set; } = string.Empty;
    /// <summary>Identificador de la Tribe cuando <see cref="StructureType"/> es Tribe.</summary>
    public long? TribeId { get; set; }
    /// <summary>Identificador del Squad cuando <see cref="StructureType"/> es Squad.</summary>
    public long? SquadId { get; set; }
    /// <summary>Identificador del Chapter cuando <see cref="StructureType"/> es Chapter.</summary>
    public long? ChapterId { get; set; }
    /// <summary>Identificador de la Guild cuando <see cref="StructureType"/> es Guild.</summary>
    public long? GuildId { get; set; }
    /// <summary>Identificador calculado desde la única estructura concreta informada.</summary>
    public long StructureId { get; private set; }
    /// <summary>Identificador del Rol Agile habilitado y configurado para la estructura.</summary>
    public long AgileRoleId { get; set; }
    /// <summary>
    /// Fecha desde la que esta configuración puede justificar asignaciones y acceso técnico.
    /// </summary>
    public DateTimeOffset? ValidFrom { get; set; }
    /// <summary>
    /// Fecha hasta la que esta configuración puede justificar asignaciones y acceso técnico; null indica vigencia sin fin definido.
    /// </summary>
    public DateTimeOffset? ValidTo { get; set; }
    /// <summary>
    /// Estado operativo de la configuración en la estructura concreta.
    /// </summary>
    public string Status { get; set; } = "Activo";
    /// <summary>
    /// Identificador del elemento de la cola que gobierna la aplicación o el retiro de esta configuración.
    /// </summary>
    public long? ExecutionQueueItemId { get; set; }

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

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<AgileStructureRoleTechnicalRole>? TechnicalRoleLinks { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<AgileStructureRoleTechnicalPermission>? TechnicalPermissionLinks { get; private set; }

    [JsonIgnore]
    public ExecutionQueueItem? ExecutionQueueItem { get; private set; }
}
