using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Prueba adjunta o registrada de que una remediación fue ejecutada.
/// </summary>
public sealed class AccessRemediationEvidence : BaseEntity
{
    /// <summary>
    /// Tarea de remediación a la que pertenece la evidencia.
    /// </summary>
    public long AccessRemediationTaskId { get; set; }
    /// <summary>
    /// Nombre original o funcional del archivo registrado.
    /// </summary>
    public string FileName { get; set; } = string.Empty;
    /// <summary>
    /// Tipo MIME del contenido, cuando corresponde.
    /// </summary>
    public string ContentType { get; set; } = string.Empty;
    /// <summary>
    /// Referencia segura que permite recuperar la evidencia desde su almacenamiento.
    /// </summary>
    public string StorageReference { get; set; } = string.Empty;
    /// <summary>
    /// Huella criptográfica del contenido usada para comprobar su integridad.
    /// </summary>
    public string ContentHash { get; set; } = string.Empty;
    /// <summary>
    /// Notas que explican qué demuestra la evidencia.
    /// </summary>
    public string Notes { get; set; } = string.Empty;

    [JsonIgnore]
    public AccessRemediationTask? AccessRemediationTask { get; private set; }
}
