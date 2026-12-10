namespace SATAxis.Application.Configuration;

public sealed record SystemTimeZoneDescriptor(
    string Id,
    string DisplayName,
    string IanaId,
    string CurrentUtcOffset,
    DateTimeOffset UtcNow,
    DateTime LocalNow
);
