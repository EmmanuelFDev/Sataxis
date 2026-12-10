using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SATAxis.Application.Certification;

public sealed record CertificationHierarchyAccessView(
    string Key,
    string AccountName,
    string AccessKind,
    string AccessCode,
    string AccessDisplayName,
    string AccessComparisonResult,
    bool Expected,
    bool Observed,
    string Criticality,
    string Recommendation,
    string EvaluationExplanation,
    bool EvidenceAvailable,
    Guid? CertificationItemId = null,
    CertificationFulfillmentTargetSnapshot? FulfillmentTarget = null,
    IReadOnlyList<CertificationEffectiveCapabilitySnapshot>? EffectiveCapabilities = null,
    IReadOnlyList<CertificationTechnicalRoleResolutionSnapshot>? TechnicalRoleResolutions = null,
    string EvaluationReasonCode = "",
    CertificationRecipientResolutionSnapshot? RecipientResolution = null,
    string ConnectorName = "",
    string? IncidentId = null
);
