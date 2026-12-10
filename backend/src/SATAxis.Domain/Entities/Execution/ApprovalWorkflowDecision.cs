using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>Evidencia individual e inmutable de un paso resuelto.</summary>
public sealed class ApprovalWorkflowDecision : PublicEntity
{
    public long ApprovalWorkflowId { get; set; }
    public int Level { get; set; }
    public Guid? ObligationId { get; set; }
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public bool ResolutionIsFixed { get; set; }
    public long SysUserId { get; set; }
    public string Username { get; set; } = string.Empty;
    public Guid? UserPublicId { get; set; }
    public string UserDisplayName { get; set; } = string.Empty;
    public string UserEmail { get; set; } = string.Empty;
    public string Decision { get; set; } = string.Empty;
    public string Comment { get; set; } = string.Empty;
    public DateTimeOffset DecidedAt { get; set; }
}
