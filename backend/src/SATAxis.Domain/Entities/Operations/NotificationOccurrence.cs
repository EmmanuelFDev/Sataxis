using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>Hecho histórico reconocible, independiente de su entrega y lectura personal.</summary>
public sealed class NotificationOccurrence : PublicEntity
{
    /// <summary>Fotografía pública e histórica del hecho, sin payloads ni datos privados de gobierno.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ContextJson { get; set; }
    public string EventKey { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public string Severity { get; set; } = "Information";
    public string SourceType { get; set; } = string.Empty;
    public Guid SourceId { get; set; }
    public string ResourceType { get; set; } = string.Empty;
    public Guid? ResourceId { get; set; }
    public string PermissionModule { get; set; } = string.Empty;
    public string PermissionAction { get; set; } = "View";
    public string Reference { get; set; } = string.Empty;
    public int? ApprovalLevel { get; set; }
    public Guid? ApprovalWorkflowId { get; set; }
    public Guid? ExecutionId { get; set; }
    public string AccessCycleKey { get; set; } = string.Empty;
}
