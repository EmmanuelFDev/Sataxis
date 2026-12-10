using SATAxis.Domain.Common;
using System.Text.Json.Serialization;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Período de una causa justificante o de una fuente de observación para una relación Cuenta-Permiso.
/// </summary>
public sealed class AccountTechnicalPermissionAssignmentSource : BaseEntity
{
    public long AccountTechnicalPermissionAssignmentId { get; set; }
    [JsonIgnore]
    public AccountTechnicalPermissionAssignment AccountTechnicalPermissionAssignment { get; set; } = null!;
    public string SourceCategory { get; set; } = TechnicalAccessAssignmentSourceCategories.Justification;
    public string SourceType { get; set; } = TechnicalAccessAssignmentSourceTypes.Manual;
    public string SourceReference { get; set; } = string.Empty;
    public string SourceRouteKey { get; set; } = string.Empty;
    public string SourceName { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public long? RequestedTechnicalRoleId { get; set; }
    public string ResolutionFingerprint { get; set; } = string.Empty;
    public string ResolutionPathsJson { get; set; } = string.Empty;
    public DateTimeOffset ValidFrom { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ValidUntil { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public string ClosureReason { get; set; } = string.Empty;
    public string Status { get; set; } = TechnicalAccessAssignmentSourceStatuses.Active;
    public Guid? CorrelationId { get; set; }
    public string EvidenceReference { get; set; } = string.Empty;

    [JsonIgnore]
    public TechnicalRole? RequestedTechnicalRole { get; private set; }
}
