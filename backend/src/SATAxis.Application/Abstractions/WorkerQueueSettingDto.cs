namespace SATAxis.Application.Abstractions;

public sealed record WorkerQueueSettingDto(
    string QueueName,
    bool Enabled,
    int MaxConcurrency,
    int PriorityWeight,
    int MaxAttempts,
    int RetryDelaySeconds,
    int TimeoutMinutes
);
