using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Evento de actividad, avance o diagnóstico registrado durante una campaña de certificación.
/// </summary>
public sealed class CertificationCampaignEvent : BaseEntity
{
    /// <summary>
    /// Identificador interno de la campaña a la que pertenece el evento.
    /// </summary>
    public long CertificationCampaignId { get; set; }
    /// <summary>
    /// Campaña asociada. Permite que EF propague la clave generada al crear ambos registros en una sola unidad de trabajo.
    /// </summary>
    [JsonIgnore]
    public CertificationCampaign CertificationCampaign { get; set; } = null!;
    /// <summary>
    /// Identificador de la ejecución concreta que originó el evento. Es nulo para eventos generales de la campaña.
    /// </summary>
    public long? CertificationCampaignRunId { get; set; }
    /// <summary>
    /// Ejecución concreta asociada. Permite que EF propague la clave generada cuando la ejecución y su primer evento se guardan juntos.
    /// </summary>
    [JsonIgnore]
    public CertificationCampaignRun? CertificationCampaignRun { get; set; }
    /// <summary>
    /// Fecha y hora en que ocurrió el evento.
    /// </summary>
    public DateTimeOffset OccurredAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Etapa del ciclo de vida de la campaña o de su ejecución en la que se produjo el evento.
    /// </summary>
    public string Stage { get; set; } = string.Empty;
    /// <summary>
    /// Nivel de severidad del evento.
    /// </summary>
    public string Level { get; set; } = "Information";
    /// <summary>
    /// Mensaje legible que describe lo ocurrido.
    /// </summary>
    public string Message { get; set; } = string.Empty;
    /// <summary>
    /// Detalle técnico adicional serializado como JSON.
    /// </summary>
    public string DetailsJson { get; set; } = "{}";
}
