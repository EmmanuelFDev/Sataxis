using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record ConnectorPublicResponse(
    Guid Id,
    Guid TechnicalPlatformId,
    string Code,
    string Name,
    string Type,
    string Status,
    bool ReadOnlyMode,
    bool SupportsRemediation,
    string Description
);
