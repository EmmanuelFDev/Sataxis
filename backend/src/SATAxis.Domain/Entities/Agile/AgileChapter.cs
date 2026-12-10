using SATAxis.Domain.Common;

using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Agrupación transversal especializada, independiente de las Tribes.
/// </summary>
public sealed class AgileChapter : PublicEntity
{
    /// <summary>
    /// Código que identifica la entidad dentro de su ámbito funcional.
    /// </summary>
    public string Code { get; set; } = string.Empty;
    /// <summary>
    /// Nombre de la entidad.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    public long? ChapterLeadPersonId { get; set; }
    /// <summary>
    /// Nombre visible de la Persona que lidera el Chapter.
    /// </summary>
    public string? ChapterLeadDisplayName { get; set; }
    /// <summary>
    /// Descripción funcional de la entidad.
    /// </summary>
    public string? Description { get; set; }
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Activo";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Person? ChapterLeadPerson { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<AgileStructureRoleConfiguration>? RoleConfigurations { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ICollection<PersonAgileRoleAssignment>? PersonRoleAssignments { get; private set; }
}
