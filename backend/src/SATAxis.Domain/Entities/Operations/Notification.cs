using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Aviso dirigido a un usuario por un evento o tarea.
/// </summary>
public sealed class Notification : PublicEntity
{
    /// <summary>
    /// Valor almacenado en Channel.
    /// </summary>
    public string Channel { get; set; } = "InApp";
    /// <summary>
    /// Identificador opcional asociado a RecipientUser.
    /// </summary>
    public long? RecipientSysUserId { get; set; }
    /// <summary>
    /// Valor almacenado en Subject.
    /// </summary>
    public string Subject { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en Body.
    /// </summary>
    public string Body { get; set; } = string.Empty;
    /// <summary>
    /// Estado actual de la entidad.
    /// </summary>
    public string Status { get; set; } = "Pending";
    /// <summary>
    /// Fecha y hora asociada a Sent.
    /// </summary>
    public DateTimeOffset? SentAt { get; set; }
    /// <summary>
    /// Tipo de la entidad o proceso que originó la notificación.
    /// </summary>
    public string SourceEntityType { get; set; } = string.Empty;
    /// <summary>
    /// Identificador interno opcional de la entidad que originó la notificación.
    /// </summary>
    public long? SourceEntityId { get; set; }

    /// <summary>Identidad durable del correo; nula para el transporte anterior y el canal InApp.</summary>
    public string? DeliveryKey { get; set; }
    public string EmailType { get; set; } = string.Empty;
    public string EmailScopeKey { get; set; } = string.Empty;
    public string RecipientKey { get; set; } = string.Empty;
    public long? RecipientPersonId { get; set; }
    public string RecipientEmail { get; set; } = string.Empty;
    public string DeliveryContextJson { get; set; } = "{}";
    public long? ExecutionQueueItemId { get; set; }
    public DateTimeOffset? LastAttemptAt { get; set; }
    public string LastAttemptOutcome { get; set; } = string.Empty;
    public string LastDeliveryErrorCode { get; set; } = string.Empty;
    public bool MayHaveBeenDelivered { get; set; }

    [JsonIgnore]
    public ExecutionQueueItem? ExecutionQueueItem { get; set; }

    [JsonIgnore]
    public SysUser? RecipientSysUser { get; private set; }
}
