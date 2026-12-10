using SATAxis.Application.Abstractions;

namespace SATAxis.Application.Configuration;

public sealed record ConfigurationActionResultDto(
    bool Succeeded,
    string Message,
    DateTimeOffset Utc
);
