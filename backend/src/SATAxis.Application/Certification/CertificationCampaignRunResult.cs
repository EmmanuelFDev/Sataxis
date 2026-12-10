using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationCampaignRunResult(
    CertificationCampaignRunSummary Run,
    IReadOnlyList<CertificationEvaluation> Evaluations,
    IReadOnlyList<CertificationAccessDeviationView> AccessDeviations,
    IReadOnlyList<CertificationAccessRemediationView> Remediations,
    IReadOnlyList<string> Events,
    IReadOnlyList<CertificationEvidenceSourceView>? EvidenceSources = null,
    CertificationEvidencePackageView? CertificationEvidencePackage = null,
    object? CampaignScope = null,
    IReadOnlyList<CertificationPersonResult>? PersonResults = null,
    IReadOnlyList<CertificationRunEventView>? EventDetails = null,
    CertificationScopeSelectionSummary? ScopeSelectionSummary = null,
    CertificationRunOverview? Overview = null,
    CertificationRunCoverage? Coverage = null,
    IReadOnlyList<CertificationRunIncident>? Incidents = null
);
