namespace SATAxis.Application.Certification;

public sealed record CertificationCampaignRunLiveResult(
    CertificationCampaignRunSummary Run,
    IReadOnlyList<string> Events,
    object? CampaignScope,
    IReadOnlyList<CertificationRunEventView> EventDetails,
    CertificationCampaignRunLiveProgress? Progress
);

/// <summary>Estado operativo sin el historial completo ni el detalle de resultados.</summary>
public sealed record CertificationCampaignRunProgressResult(CertificationCampaignRunSummary Run,
    CertificationCampaignRunLiveProgress? Progress);
