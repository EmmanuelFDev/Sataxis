using SATAxis.Application.Abstractions;

namespace SATAxis.Application.Configuration;

public sealed record DemoDataStatusDto(
    bool IsLoaded,
    bool IsActive,
    string Status,
    int ScenarioRevision,
    DateTimeOffset? LoadedAt,
    int Companies,
    int People,
    int TechnicalPlatforms,
    int BusinessApplications,
    int Roles,
    int Permissions,
    int Campaigns,
    int AccessDeviations,
    int AccessRemediationTasks,
    int TotalRecords,
    Guid? ExecutionQueueItemId = null,
    string Operation = "",
    string OperationStatus = "",
    int ProgressPercent = 0,
    string ProgressMessage = "",
    string OperationError = "",
    int Attempts = 0,
    int MaxAttempts = 0,
    string WorkerName = "",
    DateTimeOffset? LastHeartbeatAt = null,
    DateTimeOffset? LastProgressAt = null,
    DateTimeOffset? NextAttemptAt = null
)
{
    public string SetIdentifier { get; init; } = string.Empty;
    public string SetName { get; init; } = string.Empty;
    public bool HasManagedRecords { get; init; }
    public bool CanResetDatabase { get; init; }
}
