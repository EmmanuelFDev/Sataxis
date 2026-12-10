using SATAxis.Domain.Common;
using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Registro inmutable de una acción sobre una entidad auditada.
/// </summary>
public sealed class AuditLog : BaseEntity
{
    /// <summary>
    /// Valor almacenado en Timestamp.
    /// </summary>
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>
    /// Identificador opcional asociado a SysUser.
    /// </summary>
    public Guid? SysUserPublicId { get; set; }
    /// <summary>
    /// Nombre asociado a SysUser.
    /// </summary>
    public string Username { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en RoleSnapshot.
    /// </summary>
    public string RoleSnapshot { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en IpAddress.
    /// </summary>
    public string IpAddress { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en UserAgent.
    /// </summary>
    public string UserAgent { get; set; } = string.Empty;
    /// <summary>
    /// Fecha y hora asociada a Acti.
    /// </summary>
    public string Action { get; set; } = string.Empty;
    /// <summary>
    /// Tipo lógico de la entidad sobre la que se realizó la acción auditada.
    /// </summary>
    public string TargetEntityType { get; set; } = string.Empty;
    /// <summary>
    /// Identificador público opcional de la entidad sobre la que se realizó la acción auditada.
    /// </summary>
    public Guid? TargetEntityPublicId { get; set; }
    /// <summary>
    /// Representación JSON de OldValues.
    /// </summary>
    public string OldValuesJson { get; set; } = "{}";
    /// <summary>
    /// Representación JSON de NewValues.
    /// </summary>
    public string NewValuesJson { get; set; } = "{}";

    [JsonIgnore]
    public string ChangeReferenceNamesJson { get; set; } = "{}";
    /// <summary>
    /// Valor almacenado en Result.
    /// </summary>
    public string Result { get; set; } = "Success";
    /// <summary>
    /// Identificador asociado a Correlation.
    /// </summary>
    public string CorrelationId { get; set; } = string.Empty;
    /// <summary>
    /// Fecha y hora asociada a Justificati.
    /// </summary>
    public string Justification { get; set; } = string.Empty;
    /// <summary>Procedencia del Motivo registrado en el evento.</summary>
    public string OperationReasonContextJson { get; set; } = "{}";
    /// <summary>
    /// Valor almacenado en EvidenceReference.
    /// </summary>
    public string? EvidenceReference { get; set; }
    /// <summary>
    /// Código asociado a Event.
    /// </summary>
    public string EventCode { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en Module.
    /// </summary>
    public string Module { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en Category.
    /// </summary>
    public string Category { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en Severity.
    /// </summary>
    public string Severity { get; set; } = "I";
    /// <summary>
    /// Tipo asociado a Event.
    /// </summary>
    public string EventType { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en Message.
    /// </summary>
    public string Message { get; set; } = string.Empty;
    /// <summary>
    /// Origen de los datos de la entidad.
    /// </summary>
    public string Source { get; set; } = string.Empty;
    /// <summary>
    /// Ruta asociada a Request.
    /// </summary>
    public string RequestPath { get; set; } = string.Empty;
    /// <summary>
    /// Valor almacenado en HttpMethod.
    /// </summary>
    public string HttpMethod { get; set; } = string.Empty;
    /// <summary>
    /// Código asociado a Error.
    /// </summary>
    public string ErrorCode { get; set; } = string.Empty;
}
