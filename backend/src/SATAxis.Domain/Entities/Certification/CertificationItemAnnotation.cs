using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Comentario y, opcionalmente, archivo de evidencia agregado a un ítem de certificación.
/// </summary>
public sealed class CertificationItemAnnotation : BaseEntity
{
    /// <summary>
    /// Ítem de certificación al que pertenece la anotación.
    /// </summary>
    public long CertificationItemId { get; set; }

    /// <summary>
    /// Número estable de la anotación dentro de su ítem de certificación.
    /// </summary>
    public int AnnotationNumber { get; set; }

    /// <summary>
    /// Comentario aportado por el revisor.
    /// </summary>
    public string Comment { get; set; } = string.Empty;

    /// <summary>
    /// Nombre original del archivo adjunto, cuando existe.
    /// </summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>
    /// Tipo MIME declarado para la descarga segura del archivo.
    /// </summary>
    public string ContentType { get; set; } = string.Empty;

    /// <summary>
    /// Tamaño del archivo en bytes.
    /// </summary>
    public long FileSize { get; set; }

    /// <summary>
    /// Huella SHA-256 del archivo adjunto.
    /// </summary>
    public string ContentHash { get; set; } = string.Empty;

    /// <summary>
    /// Contenido binario del archivo. Nunca se expone en listados ni trazas de auditoría.
    /// </summary>
    [JsonIgnore]
    public byte[] FileContent { get; set; } = Array.Empty<byte>();

    [JsonIgnore]
    public CertificationItem? CertificationItem { get; private set; }
}
