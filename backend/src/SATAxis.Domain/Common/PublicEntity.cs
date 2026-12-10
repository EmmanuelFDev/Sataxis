using System.Text.Json.Serialization;

namespace SATAxis.Domain.Common;

/// <summary>
/// Entidad raíz direccionable desde fronteras externas mediante un identificador público.
/// </summary>
public abstract class PublicEntity : BaseEntity
{
    /// <summary>
    /// Identificador público generado por el servidor. En JSON se expone como la única propiedad id.
    /// </summary>
    [JsonPropertyName("id")]
    public Guid PublicId { get; set; } = Guid.NewGuid();
}
