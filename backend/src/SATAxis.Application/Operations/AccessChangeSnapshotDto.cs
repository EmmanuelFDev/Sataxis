using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccessChangeSnapshotDto(
    string Status,
    string BeforeJson,
    string AfterJson,
    string ReversalJson,
    DateTimeOffset CreatedAt,
    DateTimeOffset? AppliedAt,
    DateTimeOffset? RevertedAt,
    string BaseSnapshotHash,
    string EffectiveSnapshotHash,
    int Revision,
    Guid? RebasedFromExecutionQueueItemId
)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EffectiveJson { get; init; }
}
