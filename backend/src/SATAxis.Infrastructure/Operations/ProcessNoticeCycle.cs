using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Una recuperación técnica conserva el ciclo; el reintento manual identifica el fallo anterior.</summary>
internal static class ProcessNoticeCycle
{
    internal static string Key(ExecutionQueueItem task)
        => string.IsNullOrWhiteSpace(task.RecoveryOfFailureEventKey) ? "1" : task.RecoveryOfFailureEventKey;
}
