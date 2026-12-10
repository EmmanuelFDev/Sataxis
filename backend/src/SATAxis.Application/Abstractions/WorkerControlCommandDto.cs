using System.Text.Json.Serialization;

namespace SATAxis.Application.Abstractions;

public sealed record WorkerControlCommandDto(
    [property: JsonIgnore] long InternalId,
    string CommandType,
    string Status,
    Guid? RequestedBySysUserPublicId,
    DateTimeOffset RequestedAt,
    DateTimeOffset? AcknowledgedAt,
    DateTimeOffset? CompletedAt,
    string TargetWorkerName,
    string Reason,
    string ResultMessage,
    string ErrorMessage,
    string DetailsJson
);
