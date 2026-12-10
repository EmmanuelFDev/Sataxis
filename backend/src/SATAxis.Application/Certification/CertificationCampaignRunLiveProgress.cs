namespace SATAxis.Application.Certification;

public sealed record CertificationCampaignRunLiveProgress(
    Guid QueueItemId,
    string Status,
    bool IsTerminal,
    int ProgressPercent,
    int ProgressCurrent,
    int ProgressTotal,
    string ProgressMessage,
    string ErrorMessage,
    DateTimeOffset? LastProgressAt,
    bool PauseRequested = false,
    bool CancelRequested = false
);
