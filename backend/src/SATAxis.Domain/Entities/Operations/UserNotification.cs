using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

public sealed class UserNotification : PublicEntity
{
    public const int ReceiptReasonMaximumLength = 256;
    public long NotificationOccurrenceId { get; set; }
    public NotificationOccurrence Occurrence { get; set; } = null!;
    public long RecipientSysUserId { get; set; }
    public string ReceiptReason { get; set; } = string.Empty;
    public bool IsRead { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
    public bool IsArchived { get; set; }
}
