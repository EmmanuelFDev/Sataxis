namespace SATAxis.Application.Abstractions;

public sealed record WorkerRuntimeSettingsDto(
    int Threads,
    int PollIntervalSeconds,
    int LockMinutes,
    bool Paused,
    string LogLevel,
    long ConfigVersion,
    IReadOnlyList<WorkerQueueSettingDto> Queues
)
{
    public byte[] RowVersion => SATAxis.Application.Common.LogicalResourceVersion.Encode(ConfigVersion);
}
