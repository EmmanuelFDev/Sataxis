namespace SATAxis.Application.Notifications;

/// <summary>Fotografía de comunicación, sin instrucciones ejecutables ni secretos.</summary>
public sealed record EmailDeliveryContext
{
    public int Version { get; init; } = 1;
    public string EventKey { get; init; } = string.Empty;
    public Guid? OccurrenceId { get; init; }
    public Guid? RecoveryOfDeliveryId { get; init; }
    public string SourceType { get; init; } = string.Empty;
    public Guid SourceId { get; init; }
    public Guid? WorkflowId { get; init; }
    public Guid? CycleId { get; init; }
    public int? Level { get; init; }
    public Guid? ResourceId { get; init; }
    public string ResourceType { get; init; } = string.Empty;
    public string Reference { get; init; } = string.Empty;
    public DateTimeOffset OccurredAt { get; init; }
    public string ReceiptReason { get; init; } = string.Empty;
    public string DetailPath { get; init; } = string.Empty;
    public bool IncludesRequestApproval { get; init; }
    public IReadOnlyDictionary<string, string> Variables { get; init; } = new Dictionary<string, string>();
}
