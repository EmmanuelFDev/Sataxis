using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AgileExpirationPolicyDto(
    string SourceType,
    Guid? SourceId,
    string? SourceName,
    string Policy,
    int NoticeDays,
    int GraceDays,
    bool IsOverride,
    DateTimeOffset? CreatedAt = null,
    DateTimeOffset? UpdatedAt = null
)
{
    public byte[] RowVersion { get; init; } = Array.Empty<byte>();
}
