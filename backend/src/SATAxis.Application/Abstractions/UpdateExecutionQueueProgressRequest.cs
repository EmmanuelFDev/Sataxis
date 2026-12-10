using System.Text.Json.Serialization;

namespace SATAxis.Application.Abstractions;

public sealed record UpdateExecutionQueueProgressRequest(
    int? ProgressPercent = null,
    long? ProgressCurrent = null,
    long? ProgressTotal = null,
    string? ProgressMessage = null,
    [property: JsonIgnore] string? CheckpointToken = null
);
