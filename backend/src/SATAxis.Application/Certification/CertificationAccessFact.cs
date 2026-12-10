using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationAccessFact(
    long? PersonId,
    long? AccountId,
    long? OrganizationUnitId,
    long? PositionId,
    long? LaborRoleId,
    long? TechnicalPlatformId,
    long? BusinessApplicationId,
    string AccessKind,
    long? AccessId,
    string AccessCode,
    string AccessDisplayName,
    string Criticality,
    bool IsOrphan,
    IReadOnlyList<CertificationAccessSource> ExpectedSources,
    IReadOnlyList<CertificationObservedSource> ObservedSources,
    bool EvidenceAvailable = true,
    CertificationFulfillmentTargetSnapshot? FulfillmentTarget = null,
    IReadOnlyList<CertificationEffectiveCapabilitySnapshot>? EffectiveCapabilities = null,
    IReadOnlyList<CertificationTechnicalRoleResolutionSnapshot>? TechnicalRoleResolutions = null,
    string EvaluationReasonCode = "",
    CertificationRecipientResolutionSnapshot? RecipientResolution = null,
    bool ObservedIdentityVerified = true,
    string EvidenceFailureExplanation = "",
    bool ExternalAccountAbsenceConfirmed = false,
    string EvidenceInformation = ""
)
{
    public string CanonicalKey => string.Join('|', new[]
    {
        PersonId?.ToString() ?? "orphan",
        AccountId?.ToString() ?? "no-account",
        BusinessApplicationId?.ToString() ?? "no-app",
        TechnicalPlatformId?.ToString() ?? "no-technical-platform",
        AccessKind.Trim().ToUpperInvariant(),
        AccessId?.ToString() ?? AccessCode.Trim().ToUpperInvariant()
    });
}
