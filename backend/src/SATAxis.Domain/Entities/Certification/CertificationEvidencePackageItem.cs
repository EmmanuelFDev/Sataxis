using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Pieza individual de evidencia incluida en un paquete.
/// </summary>
public sealed class CertificationEvidencePackageItem : BaseEntity
{
    /// <summary>
    /// Identificador del paquete que contiene esta evidencia.
    /// </summary>
    public long CertificationEvidencePackageId { get; set; }
    /// <summary>
    /// Tipo de evidencia incluida.
    /// </summary>
    public string EvidenceType { get; set; } = string.Empty;
    /// <summary>
    /// Identificador de la entidad de origen, cuando la evidencia proviene de una entidad persistida.
    /// </summary>
    public long? SourceEntityId { get; set; }
    /// <summary>
    /// Nombre legible de la evidencia.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>
    /// Contenido de la evidencia serializado como JSON.
    /// </summary>
    public string EvidenceJson { get; set; } = "{}";
    /// <summary>
    /// Huella de integridad del contenido de esta evidencia.
    /// </summary>
    public string ContentHash { get; set; } = string.Empty;

    [JsonIgnore]
    public CertificationEvidencePackage? CertificationEvidencePackage { get; private set; }
}
