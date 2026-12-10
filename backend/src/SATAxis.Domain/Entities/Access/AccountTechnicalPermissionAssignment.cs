using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Estado efectivo único de un Permiso Técnico directo sobre una Cuenta.
/// </summary>
public sealed class AccountTechnicalPermissionAssignment : PublicEntity
{
    /// <summary>
    /// Identificador asociado a Account.
    /// </summary>
    public long AccountId { get; set; }
    /// <summary>
    /// Relación Cuenta-Aplicación que originó o contextualiza la asignación.
    /// </summary>
    public long? ApplicationConnectorAccountRecipientId { get; set; }
    /// <summary>
    /// Identificador asociado a TechnicalPermission.
    /// </summary>
    public long TechnicalPermissionId { get; set; }
    /// <summary>
    /// Resumen informativo de las fuentes vigentes. No es autoridad para decidir acceso.
    /// </summary>
    public string SourceSummary { get; set; } = string.Empty;
    /// <summary>
    /// Fecha y hora de la primera observación confirmada del Permiso Técnico presente.
    /// </summary>
    public DateTimeOffset? GrantedAt { get; set; }
    /// <summary>
    /// Estado físico deseado según las fuentes justificantes vigentes.
    /// </summary>
    public string DesiredState { get; set; } = TechnicalAccessAssignmentStates.Absent;
    /// <summary>
    /// Estado físico observado mediante consulta, sincronización o verificación.
    /// </summary>
    public string ObservedState { get; set; } = TechnicalAccessAssignmentStates.Unknown;
    /// <summary>
    /// Fecha y hora de la última observación de plataforma.
    /// </summary>
    public DateTimeOffset? LastObservedAt { get; set; }
    /// <summary>
    /// Fecha y hora de la última verificación de postcondición.
    /// </summary>
    public DateTimeOffset? LastVerifiedAt { get; set; }
    /// <summary>
    /// Referencia de la última evidencia que confirmó el estado físico.
    /// </summary>
    public string EvidenceReference { get; set; } = string.Empty;
    /// <summary>
    /// Estado informativo compatible, derivado exclusivamente del estado observado.
    /// </summary>
    [NotMapped]
    public string Status => ObservedState switch
    {
        TechnicalAccessAssignmentStates.Present => "Active",
        _ => "Inactive"
    };

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Account? Account { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalPermission? TechnicalPermission { get; private set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ApplicationConnectorAccountRecipient? ApplicationConnectorAccountRecipient { get; private set; }

    [JsonIgnore]
    public ICollection<AccountTechnicalPermissionAssignmentSource>? Sources { get; private set; }
}
