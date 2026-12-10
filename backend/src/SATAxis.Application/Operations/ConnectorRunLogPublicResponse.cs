using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record ConnectorRunLogPublicResponse(
    Guid ConnectorRunId,
    DateTimeOffset Timestamp,
    string Level,
    string Message,
    string DetailsJson
);
