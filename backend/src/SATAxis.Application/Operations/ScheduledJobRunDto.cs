using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record ScheduledJobRunDto(
    Guid RunId,
    Guid JobId,
    string Status,
    string ResultMessage,
    string DetailsJson,
    AccessChangeTaskDto? GovernedTask = null
);
