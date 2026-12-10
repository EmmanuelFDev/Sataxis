using SATAxis.Application.Abstractions;

namespace SATAxis.Infrastructure.Operations;

internal static class AccessRemediationQueueResources
{
    internal static EnqueueExecutionResourceRequest ForConnection(long id)
        => new($"AccountTechnicalConnection:{id}", $"Cuenta-Conector #{id}");

    internal static EnqueueExecutionResourceRequest ForAccount(long id)
        => new($"Account:{id}", $"Cuenta #{id}");
}
