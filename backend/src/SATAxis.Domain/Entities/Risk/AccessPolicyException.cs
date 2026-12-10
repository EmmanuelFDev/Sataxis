using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Excepción temporal o aprobada que justifica un acceso fuera de regla.
/// </summary>
public sealed class AccessPolicyException : PublicEntity
{
    /// <summary>
    /// Campaña de certificación dentro de la cual rige la excepción, cuando corresponde.
    /// </summary>
    public long? CertificationCampaignId { get; set; }
    /// <summary>
    /// Ítem de certificación exceptuado, cuando la excepción tiene ese alcance.
    /// </summary>
    public long? CertificationItemId { get; set; }
    /// <summary>
    /// Desvío de acceso cubierto por la excepción, cuando corresponde.
    /// </summary>
    public long? AccessDeviationId { get; set; }
    /// <summary>
    /// Justificación funcional aprobada para mantener temporalmente el acceso.
    /// </summary>
    public string Justification { get; set; } = string.Empty;
    /// <summary>
    /// Momento a partir del cual la excepción deja de ser válida.
    /// </summary>
    public DateTimeOffset ExpiresAt { get; set; }
    /// <summary>
    /// Usuario del Sistema que aprobó la excepción.
    /// </summary>
    public long? ApprovedBySysUserId { get; set; }
    /// <summary>
    /// Estado vigente de la excepción dentro de su ciclo de aprobación.
    /// </summary>
    public string Status { get; set; } = "Active";

    [JsonIgnore]
    public AccessDeviation? AccessDeviation { get; private set; }

    [JsonIgnore]
    public CertificationCampaign? CertificationCampaign { get; private set; }

    [JsonIgnore]
    public CertificationItem? CertificationItem { get; private set; }

    [JsonIgnore]
    public SysUser? ApprovedBySysUser { get; private set; }
}
