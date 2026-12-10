using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Paquete auditable que reúne la evidencia producida por una ejecución de campaña.
/// </summary>
public sealed class CertificationEvidencePackage : PublicEntity
{
    /// <summary>
    /// Número legible y único asignado al paquete.
    /// </summary>
    public string PackageNumber { get; set; } = string.Empty;
    /// <summary>
    /// Identificador obligatorio de la ejecución concreta que produjo el paquete; mediante ella se obtiene la campaña.
    /// </summary>
    public long CertificationCampaignRunId { get; set; }
    /// <summary>
    /// Nombre descriptivo del paquete.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    /// <summary>
    /// Estado de generación y disponibilidad del paquete.
    /// </summary>
    public string Status { get; set; } = "Generated";
    /// <summary>
    /// Fecha y hora en que se generó el paquete.
    /// </summary>
    public DateTimeOffset GeneratedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Resumen JSON del alcance certificado.
    /// </summary>
    public string ScopeSummaryJson { get; set; } = "{}";
    /// <summary>
    /// Huella de integridad calculada sobre las evidencias incluidas.
    /// </summary>
    public string IntegrityHash { get; set; } = string.Empty;
    /// <summary>
    /// Referencia a la ubicación lógica o física donde se conserva el paquete.
    /// </summary>
    public string StorageReference { get; set; } = string.Empty;

    [JsonIgnore]
    public CertificationCampaignRun? CertificationCampaignRun { get; private set; }

    [JsonIgnore]
    public ICollection<CertificationEvidencePackageItem>? Items { get; private set; }
}
