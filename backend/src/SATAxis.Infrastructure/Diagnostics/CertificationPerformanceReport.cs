namespace SATAxis.Infrastructure.Diagnostics;

internal sealed record CertificationPerformanceReport(
    int FormatVersion,
    Guid CampaignId,
    Guid RunId,
    Guid? ExecutionQueueItemPublicId,
    string Outcome,
    string AssemblyVersion,
    Guid ModuleVersionId,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset FinishedAtUtc,
    double ElapsedMilliseconds,
    int DroppedMeasurements,
    IReadOnlyList<CertificationPerformanceMeasurement> Measurements)
{
    public IReadOnlyList<IdentityTrackedGraphSample> IdentityGraphSamples { get; init; } = [];
    public int DroppedIdentityGraphSamples { get; init; }
}
