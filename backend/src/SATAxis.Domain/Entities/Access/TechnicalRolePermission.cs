using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Permiso contenido por un rol técnico.
/// </summary>
public sealed class TechnicalRolePermission
{
    /// <summary>
    /// Identificador numérico interno de la entidad.
    /// </summary>
    public long Id { get; set; }

    /// <summary>
    /// Identificador asociado a Role.
    /// </summary>
    public long TechnicalRoleId { get; set; }
    /// <summary>
    /// Identificador asociado a TechnicalPermission.
    /// </summary>
    public long TechnicalPermissionId { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalRole? TechnicalRole { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalPermission? TechnicalPermission { get; private set; }
}
