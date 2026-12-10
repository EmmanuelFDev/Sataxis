namespace SATAxis.Domain.Entities;

/// <summary>Transición anexada a un evento histórico, compartida por todos sus destinatarios.</summary>
public sealed class NotificationFollowUp
{
    public long Id { get; set; }
    public long NotificationOccurrenceId { get; set; }
    public NotificationOccurrence Occurrence { get; set; } = null!;
    public string EvidenceKey { get; set; } = string.Empty;
    public Guid? EvidenceEventId { get; set; }
    public string State { get; set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; set; }
    public bool IsFinal { get; set; }
}
