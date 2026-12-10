using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>Decisión individual sobre un aporte formal o Agile. La vigencia pertenece a la asignación.</summary>
public sealed class PersonAccessExclusion : PublicEntity
{
    public long PersonId { get; set; }
    public long? OrganizationUnitId { get; set; }
    public long? PositionId { get; set; }
    public long? AgileRoleId { get; set; }
    public long? TribeId { get; set; }
    public long? SquadId { get; set; }
    public long? ChapterId { get; set; }
    public long? GuildId { get; set; }
    public long? LaborRoleId { get; set; }
    public long? TechnicalRoleId { get; set; }
    public long? TechnicalPermissionId { get; set; }
    // Sólo una preparación tiene una asignación pendiente. Al comenzar, la regla pertenece al contexto.
    public long? PendingPositionAssignmentId { get; set; }
    public long? PendingAgileAssignmentId { get; set; }
    public long? WithdrawsId { get; set; }
    public string Reason { get; set; } = string.Empty;
    public string? RemovalReason { get; set; }
}
