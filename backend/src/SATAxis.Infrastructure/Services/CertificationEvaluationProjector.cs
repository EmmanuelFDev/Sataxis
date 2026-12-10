using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

internal static class CertificationEvaluationProjector
{
    internal static CertificationEvaluation Project(
        CertificationItem item
    )
        => Project(item, []);

    internal static CertificationEvaluation Project(CertificationItem item,
        IReadOnlyList<CertificationEvidenceSourceResult> sources)
        => CertificationExternalAccountIdentification.Project(BuildEvaluation(item), sources);

    internal static CertificationEvaluation ProjectWithSourceAvailability(CertificationItem item, Func<Guid, bool> sourceIsAvailable)
        => CertificationExternalAccountIdentification.ProjectWithSourceAvailability(BuildEvaluation(item), sourceIsAvailable);

    private static CertificationEvaluation BuildEvaluation(CertificationItem item)
    {
        var expected = Deserialize<List<CertificationAccessSource>>(item.ExpectedAccessSourcesJson)
                       ?? new List<CertificationAccessSource>();
        var observed = Deserialize<List<CertificationObservedSource>>(item.ObservedAccessSourcesJson)
                       ?? new List<CertificationObservedSource>();
        var fulfillmentTarget = Deserialize<CertificationFulfillmentTargetSnapshot>(
            item.FulfillmentTargetSnapshotJson);
        var effectiveCapabilities = Deserialize<List<CertificationEffectiveCapabilitySnapshot>>(
                                        item.EffectiveCapabilitiesSnapshotJson)
                                    ?? new List<CertificationEffectiveCapabilitySnapshot>();
        var technicalRoleResolutions = Deserialize<List<CertificationTechnicalRoleResolutionSnapshot>>(
                                           item.TechnicalRoleResolutionSnapshotJson)
                                       ?? new List<CertificationTechnicalRoleResolutionSnapshot>();
        var evaluationReasonCode = CertificationAccessEvaluationEvidenceReader.ReadEvaluationReasonCode(
            item.AccessEvaluationEvidenceJson);
        var recipientResolution = CertificationAccessEvaluationEvidenceReader.ReadRecipientResolution(
            item.AccessEvaluationEvidenceJson);
        var recipientCoverageIncomplete = evaluationReasonCode.Equals(
                                              CertificationEvaluationReasonCodes.MissingRecipientAccount,
                                              StringComparison.OrdinalIgnoreCase)
                                          || evaluationReasonCode.Equals(
                                              CertificationEvaluationReasonCodes.AmbiguousRecipientAccount,
                                              StringComparison.OrdinalIgnoreCase)
                                          || evaluationReasonCode.Equals(
                                              CertificationEvaluationReasonCodes.MissingApplicationConnector,
                                              StringComparison.OrdinalIgnoreCase);
        var evidenceAvailable = item.AccessComparisonResult != CertificationAccessComparisonResults.NotEvaluable
                                || recipientCoverageIncomplete;

        var evaluation = new CertificationEvaluation(
            item.CanonicalAccessKey,
            item.PersonId,
            item.AccountId,
            item.TechnicalPlatformId,
            item.BusinessApplicationId,
            item.AccessKind,
            item.TechnicalPermissionId ?? item.TechnicalRoleId,
            item.AccessCode,
            item.AccessDisplayName,
            item.AccessComparisonResult,
            item.IsExpectedAccess,
            item.IsObservedAccess,
            item.Criticality,
            string.Empty,
            item.EvaluationExplanation,
            expected,
            observed,
            evidenceAvailable,
            CertificationItemId: item.PublicId,
            FulfillmentTarget: fulfillmentTarget,
            EffectiveCapabilities: effectiveCapabilities,
            TechnicalRoleResolutions: technicalRoleResolutions,
            EvaluationReasonCode: evaluationReasonCode,
            RecipientResolution: recipientResolution,
            ConnectorName: CertificationAccessEvaluationEvidenceReader.ReadConnectorName(
                item.AccessEvaluationEvidenceJson))
        { Diagnostic = CertificationAccessEvaluationEvidenceReader.ReadDiagnostic(item.AccessEvaluationEvidenceJson) };
        return evaluation;
    }

    private static T? Deserialize<T>(
        string json
    )
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json);
        }
        catch
        {
            return default;
        }
    }
}
