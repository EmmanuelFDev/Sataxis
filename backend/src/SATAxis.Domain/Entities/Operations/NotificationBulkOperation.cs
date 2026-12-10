using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>Selección inicial y resultado de una operación personal reanudable.</summary>
public sealed class NotificationBulkOperation : PublicEntity
{
    public long SysUserId { get; set; }
    public Guid OperationId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string SelectedIdsJson { get; set; } = "[]";
    public string CompletedIdsJson { get; set; } = "[]";
    public int Omitted { get; set; }
    public int Modified { get; set; }
    public bool IsCompleted { get; set; }
}
