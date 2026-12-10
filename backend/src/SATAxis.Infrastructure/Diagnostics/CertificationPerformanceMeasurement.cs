namespace SATAxis.Infrastructure.Diagnostics;

internal sealed record CertificationPerformanceMeasurement(
    string Phase,
    Guid? ConnectorId,
    int Invocations,
    int InterruptedInvocations,
    long Items,
    double ElapsedMilliseconds,
    double MaximumMilliseconds,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset FinishedAtUtc);
