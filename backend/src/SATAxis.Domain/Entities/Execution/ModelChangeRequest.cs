using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>Identidad de la propuesta. Un trabajo sólo existe si se programa su aplicación.</summary>
public sealed class ModelChangeRequest : PublicEntity
{
    public string EntityType { get; set; } = string.Empty;
    public long EntityId { get; set; }
    public string OperationType { get; set; } = string.Empty;
    public int OperationVersion { get; set; } = 1;
    public long RequestedBySysUserId { get; set; }
    public string RequestSource { get; set; } = string.Empty;
    public string CorrelationId { get; set; } = string.Empty;
    [JsonIgnore] public Guid SubmissionKey { get; set; }
    [JsonIgnore] public string IntentHash { get; set; } = string.Empty;
    [JsonIgnore] public string PolicyScopesJson { get; set; } = "[]";
    [JsonIgnore] public string PayloadJson { get; set; } = "{}";
    [JsonIgnore] public string ResourceKeysJson { get; set; } = "[]";
    public string ApprovalStatus { get; set; } = ModelChangeApprovalStatuses.NotRequired;
    public string Status { get; set; } = ModelChangeRequestStatuses.Accepted;
    public DateTimeOffset? ApprovedAt { get; set; }
    public DateTimeOffset? AppliedAt { get; set; }
    public DateTimeOffset? ScheduledAt { get; set; }
    public long? ExecutionQueueItemId { get; set; }
    [JsonIgnore] public ModelChangeSnapshot Snapshot { get; set; } = null!;
}
