using SATAxis.Application.Abstractions;

namespace SATAxis.Application.Configuration;

public sealed record DemoDataActionRequest(
    string? Confirmation = null,
    string? SetIdentifier = null
);
