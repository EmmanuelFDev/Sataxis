using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Application.Diagnostics;

namespace SATAxis.Application.Certification;

public sealed record CertificationEvaluation(
    string CanonicalKey,
    long? PersonId,
    long? AccountId,
    long? TechnicalPlatformId,
    long? BusinessApplicationId,
    string AccessKind,
    long? AccessId,
    string AccessCode,
    string AccessDisplayName,
    string AccessComparisonResult,
    bool Expected,
    bool Observed,
    string Criticality,
    string Recommendation,
    string EvaluationExplanation,
    IReadOnlyList<CertificationAccessSource> ExpectedSources,
    IReadOnlyList<CertificationObservedSource> ObservedSources,
    bool EvidenceAvailable = true,
    string PersonName = "",
    string EmployeeNumber = "",
    string AccountName = "",
    string TechnicalPlatformName = "",
    string ApplicationName = "",
    string OrganizationUnitName = "",
    Guid? CertificationItemId = null,
    CertificationFulfillmentTargetSnapshot? FulfillmentTarget = null,
    IReadOnlyList<CertificationEffectiveCapabilitySnapshot>? EffectiveCapabilities = null,
    IReadOnlyList<CertificationTechnicalRoleResolutionSnapshot>? TechnicalRoleResolutions = null,
    string EvaluationReasonCode = "",
    CertificationRecipientResolutionSnapshot? RecipientResolution = null,
    string ConnectorName = "",
    string? IncidentId = null
)
{
    public ExternalOperationErrorDiagnostic? Diagnostic { get; init; }
}
