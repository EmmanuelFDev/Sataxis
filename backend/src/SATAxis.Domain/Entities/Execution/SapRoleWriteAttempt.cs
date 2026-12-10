using SATAxis.Domain.Common;

namespace SATAxis.Domain.Entities;

/// <summary>Registro durable previo al RFC. Su resolución no reescribe la tarea fallida.</summary>
public sealed class SapRoleWriteAttempt : PublicEntity
{
    public long AccessRemediationTaskId { get; set; }
    public string AccountName { get; set; } = "";
    public string SapClient { get; set; } = "";
    public string TargetFingerprint { get; set; } = "";
    public DateTimeOffset? ResolvedAt { get; set; }
    public long? RecoveryExecutionQueueItemId { get; set; }
    public string ResolutionJson { get; set; } = "{}";
    public AccessRemediationTask AccessRemediationTask { get; private set; } = null!;
}
