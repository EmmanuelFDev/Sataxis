using System.Text.Json.Serialization;
using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>
/// Aprobación individual y auditable de una tarea de remediación.
/// </summary>
public sealed class AccessRemediationApproval : BaseEntity
{
    public long AccessRemediationTaskId { get; set; }
    public long ApproverSysUserId { get; set; }
    public Guid? ObligationId { get; set; }
    public Guid? CycleId { get; set; }
    public string Comment { get; set; } = string.Empty;
    public DateTimeOffset ApprovedAt { get; set; }

    [JsonIgnore]
    public AccessRemediationTask? AccessRemediationTask { get; private set; }

    [JsonIgnore]
    public SysUser? ApproverSysUser { get; private set; }
}
