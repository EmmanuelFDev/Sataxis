using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    // La acción autoriza una oportunidad; sólo el claim cuenta su ejecución.
    private static void AuthorizeAdditionalAttempt(ExecutionQueueItem item)
        => item.MaxAttempts = checked(Math.Max(item.MaxAttempts, item.Attempts) + 1);
}
