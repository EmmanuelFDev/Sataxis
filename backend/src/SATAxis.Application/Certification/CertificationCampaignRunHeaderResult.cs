namespace SATAxis.Application.Certification;

/// <summary>Cabecera de consulta; las filas de las pestañas tienen consultas independientes.</summary>
public sealed record CertificationCampaignRunHeaderResult(
    CertificationCampaignRunSummary Run,
    CertificationRunOverviewCounts Overview,
    CertificationScopeSelectionSummary? ScopeSelectionSummary,
    object? CampaignScope,
    IReadOnlyList<CertificationEvidenceSourceView> EvidenceSources,
    CertificationEvidencePackageView? CertificationEvidencePackage,
    CertificationFindingSeverityCounts FindingSeverities);

public sealed record CertificationFindingSeverityCounts(int Critical,int High,int Medium,int Low);
