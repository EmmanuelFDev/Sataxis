namespace SATAxis.Application.Abstractions;

public sealed record WorkerNodeDto(
    string WorkerName,
    string MachineName,
    string ServiceVersion,
    string Status,
    int ConfiguredThreads,
    int ActiveThreads,
    long ConfigVersion,
    DateTimeOffset LastHeartbeatAt,
    DateTimeOffset StartedAt,
    string DetailsJson
);
