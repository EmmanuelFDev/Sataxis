using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

internal static class CertificationItemBuilder
{
    internal static IReadOnlyList<CertificationItem> Build(
        long campaignId,
        CertificationCampaignRun run,
        IReadOnlyList<CertificationEvaluation> evaluations,
        DateTimeOffset evaluatedAt
    )
    {
        var items = new List<CertificationItem>(evaluations.Count);

        for (var index = 0; index < evaluations.Count; index++)
        {
            var evaluation = evaluations[index];
            items.Add(
                new CertificationItem
                {
                    CertificationCampaignId = campaignId,
                    CertificationCampaignRunId = run.Id,
                    SequenceNumber = index + 1,
                    PersonId = evaluation.PersonId,
                    AccountId = evaluation.AccountId,
                    TechnicalPlatformId = evaluation.TechnicalPlatformId,
                    BusinessApplicationId = evaluation.BusinessApplicationId,
                    TechnicalRoleId = evaluation.AccessKind == CertificationAccessKinds.TechnicalRole
                        ? evaluation.AccessId
                        : null,
                    TechnicalPermissionId = evaluation.AccessKind == CertificationAccessKinds.TechnicalPermission
                        ? evaluation.AccessId
                        : null,
                    AccessKind = evaluation.AccessKind,
                    CanonicalAccessKey = evaluation.CanonicalKey,
                    AccessCode = evaluation.AccessCode,
                    AccessDisplayName = evaluation.AccessDisplayName,
                    AccessComparisonResult = evaluation.AccessComparisonResult,
                    IsExpectedAccess = evaluation.Expected,
                    IsObservedAccess = evaluation.Observed,
                    ExpectedAccessSourcesJson = JsonSerializer.Serialize(evaluation.ExpectedSources),
                    ObservedAccessSourcesJson = JsonSerializer.Serialize(evaluation.ObservedSources),
                    FulfillmentTargetSnapshotJson = JsonSerializer.Serialize(evaluation.FulfillmentTarget),
                    EffectiveCapabilitiesSnapshotJson = JsonSerializer.Serialize(
                        evaluation.EffectiveCapabilities
                        ?? Array.Empty<CertificationEffectiveCapabilitySnapshot>()),
                    TechnicalRoleResolutionSnapshotJson = JsonSerializer.Serialize(
                        evaluation.TechnicalRoleResolutions
                        ?? Array.Empty<CertificationTechnicalRoleResolutionSnapshot>()),
                    AccessEvaluationEvidenceJson = JsonSerializer.Serialize(new
                    {
                        policyVersion = run.EvaluationVersion,
                        expected = evaluation.ExpectedSources,
                        observed = evaluation.ObservedSources,
                        fulfillmentTarget = evaluation.FulfillmentTarget,
                        effectiveCapabilities = evaluation.EffectiveCapabilities,
                        technicalRoleResolutions = evaluation.TechnicalRoleResolutions,
                        comparison = evaluation.AccessComparisonResult,
                        evidenceAvailable = evaluation.EvidenceAvailable,
                        evaluationReasonCode = evaluation.EvaluationReasonCode,
                        recipientResolution = evaluation.RecipientResolution,
                        connectorName = evaluation.ConnectorName,
                        diagnostic = evaluation.Diagnostic,
                        evaluatedAt
                    }),
                    EvaluationExplanation = evaluation.EvaluationExplanation,
                    EvaluatedAt = evaluatedAt,
                    EvaluationVersion = run.EvaluationVersion,
                    Criticality = evaluation.Criticality,
                    EvidencePackageItemReference =
                        $"certification-run:{run.PublicId}/item:{evaluation.CanonicalKey}"
                });
        }

        return items;
    }
}
