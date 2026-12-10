using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

internal static class CertificationAccessDeviationBuilder
{
    internal static IReadOnlyList<AccessDeviation> Build(
        long campaignId,
        long certifierSysUserId,
        IReadOnlyList<CertificationEvaluation> evaluations,
        IReadOnlyList<CertificationItem> items
    )
    {
        var deviations = new List<AccessDeviation>();

        for (var index = 0; index < evaluations.Count; index++)
        {
            var evaluation = evaluations[index];
            if (evaluation.AccessComparisonResult is CertificationAccessComparisonResults.Compliant
                or CertificationAccessComparisonResults.NotEvaluable
                or CertificationAccessComparisonResults.NotApplicable)
            {
                continue;
            }

            deviations.Add(
                new AccessDeviation
                {
                    DeviationNumber = ExecutionIdentifierGenerator.CreateCertificationDeviationNumber(),
                    CertificationCampaignId = campaignId,
                    CertificationItemId = items[index].Id,
                    DeviationType = ToDeviationType(evaluation.AccessComparisonResult),
                    Status = AccessDeviationStatuses.Open,
                    Severity = CertificationCriticalityRanker.ToSeverity(evaluation.Criticality),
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
                    AssignedSysUserId = certifierSysUserId,
                    Description = evaluation.EvaluationExplanation,
                    RecommendedAction = evaluation.Recommendation
                });
        }

        return deviations;
    }

    private static string ToDeviationType(
        string result
    )
    {
        return result switch
        {
            CertificationAccessComparisonResults.Missing => AccessDeviationTypes.MissingRequiredAccess,
            CertificationAccessComparisonResults.Orphan => AccessDeviationTypes.OrphanAccount,
            CertificationAccessComparisonResults.Excess
                or CertificationAccessComparisonResults.Forbidden => AccessDeviationTypes.UnauthorizedAccess,
            _ => AccessDeviationTypes.MatrixMismatch
        };
    }
}
