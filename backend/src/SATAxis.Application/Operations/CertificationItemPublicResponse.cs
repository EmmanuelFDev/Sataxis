using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record CertificationItemPublicResponse(
    Guid Id,
    Guid CertificationCampaignId,
    Guid CertificationCampaignRunId,
    Guid? PersonId,
    Guid? AccountId,
    Guid? TechnicalPlatformId,
    Guid? BusinessApplicationId,
    Guid? TechnicalRoleId,
    Guid? TechnicalPermissionId,
    Guid? AccessDeviationId,
    int SequenceNumber,
    string AccessKind,
    string CanonicalAccessKey,
    string AccessCode,
    string AccessDisplayName,
    string AccessComparisonResult,
    bool IsExpectedAccess,
    bool IsObservedAccess,
    string ExpectedAccessSourcesJson,
    string ObservedAccessSourcesJson,
    string AccessEvaluationEvidenceJson,
    string FulfillmentTargetSnapshotJson,
    string EffectiveCapabilitiesSnapshotJson,
    string TechnicalRoleResolutionSnapshotJson,
    string EvaluationExplanation,
    DateTimeOffset? EvaluatedAt,
    string EvaluationVersion,
    string Criticality,
    string EvidencePackageItemReference,
    DateTimeOffset CreatedAt
);
