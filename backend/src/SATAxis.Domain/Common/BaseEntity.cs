using System.Text.Json.Serialization;

namespace SATAxis.Domain.Common;

/// <summary>
/// Define la identidad interna, auditoría, eliminación lógica y control de concurrencia comunes de las entidades persistentes.
/// </summary>
public abstract class BaseEntity
{
    /// <summary>
    /// Identificador numérico interno de la entidad.
    /// </summary>
    [JsonIgnore]
    public long Id { get; set; }

    /// <summary>
    /// Fecha y hora de creación de la entidad.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Fecha y hora de la última actualización de la entidad.
    /// </summary>
    public DateTimeOffset? UpdatedAt { get; set; }
    /// <summary>
    /// Fecha y hora de eliminación lógica de la entidad.
    /// </summary>
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>
    /// FK interna opcional al usuario que creó la entidad.
    /// </summary>
    [JsonIgnore]
    public long? CreatedBySysUserId { get; set; }

    /// <summary>
    /// FK interna opcional al usuario que actualizó la entidad.
    /// </summary>
    [JsonIgnore]
    public long? UpdatedBySysUserId { get; set; }

    /// <summary>
    /// FK interna opcional al usuario que eliminó la entidad.
    /// </summary>
    [JsonIgnore]
    public long? DeletedBySysUserId { get; set; }
    /// <summary>
    /// Indica si la entidad fue eliminada lógicamente.
    /// </summary>
    public bool IsDeleted { get; set; }
    /// <summary>
    /// Versión binaria usada para controlar la concurrencia de la entidad.
    /// </summary>
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}
