using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record ScheduleAccessChangeTaskRequest(
    IReadOnlyList<Guid>? Ids,
    DateTimeOffset ScheduledAt,
    string? OperationReason = null
);
