namespace SATAxis.Application.Abstractions;

public sealed record EnqueueExecutionResourceRequest(
    string ResourceKey,
    string SafeDescription
);
