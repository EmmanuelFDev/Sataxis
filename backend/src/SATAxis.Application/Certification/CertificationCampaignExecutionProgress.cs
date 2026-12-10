namespace SATAxis.Application.Certification;

public sealed record CertificationCampaignExecutionProgress(
    int Percent,
    long Current,
    long Total,
    string Message,
    bool IsSafeCheckpoint = false,
    bool IsResultCommitted = false
);
