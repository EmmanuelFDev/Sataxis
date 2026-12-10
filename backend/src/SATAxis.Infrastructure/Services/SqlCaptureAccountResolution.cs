namespace SATAxis.Infrastructure.Services;

internal sealed record SqlCaptureAccountResolution(
    string? ExternalAccountId,
    string ObservationStatus,
    string Message);
