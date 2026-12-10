using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record ConnectorRawSnapshotPublicResponse(
    Guid ConnectorRunId,
    string SourceType,
    string ContentJson,
    string Hash,
    int RecordCount
);
