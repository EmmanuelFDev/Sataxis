using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

internal static class CertificationRunCompletionUpdater
{
    internal static CertificationCampaignEvent Complete(
        CertificationCampaign campaign,
        CertificationCampaignRun run,
        IReadOnlyList<CertificationEvaluation> evaluations,
        IReadOnlyList<AccessDeviation> accessDeviations,
        CertificationEvidencePreparationResult evidence,
        DateTimeOffset finishedAt
    )
    {
        var notEvaluableCount = Count(
            evaluations,
            CertificationAccessComparisonResults.NotEvaluable);
        var evaluatedCount = evaluations.Count - notEvaluableCount;

        run.TotalItems = evaluations.Count;
        run.EvaluatedCount = evaluatedCount;
        run.NotEvaluableCount = notEvaluableCount;
        run.CompliantCount = Count(
            evaluations,
            CertificationAccessComparisonResults.Compliant);
        run.MissingCount = Count(
            evaluations,
            CertificationAccessComparisonResults.Missing);
        run.ExcessCount = Count(
            evaluations,
            CertificationAccessComparisonResults.Excess);
        run.OrphanCount = Count(
            evaluations,
            CertificationAccessComparisonResults.Orphan);
        run.ForbiddenCount = Count(
            evaluations,
            CertificationAccessComparisonResults.Forbidden);
        run.RemediationCount = 0;
        run.Status = CertificationCampaignRunStatuses.PendingVerification;
        run.FinishedAt = finishedAt;
        run.SummaryJson = JsonSerializer.Serialize(new
        {
            run.TotalItems,
            run.EvaluatedCount,
            run.NotEvaluableCount,
            run.CompliantCount,
            run.MissingCount,
            run.ExcessCount,
            run.OrphanCount,
            run.ForbiddenCount,
            run.EvidenceStatus,
            run.AvailableEvidenceSourceCount,
            run.UnavailableEvidenceSourceCount,
            accessDeviations = accessDeviations.Count,
            remediationEnabled = false,
            accessRemediationTasks = 0,
            evidenceSources = evidence.Sources,
            policyVersion = run.EvaluationVersion
        });

        campaign.LastExecutionStatus = run.Status;
        campaign.LastExecutionSummaryJson = run.SummaryJson;
        if (run.TriggerSource != CertificationExecutionSources.ManualAdditional && run.ScheduledOccurrenceAt.HasValue)
        {
            if (campaign.RecurrenceStatus == CertificationCampaignRecurrenceStatuses.Active
                && !campaign.NextOccurrenceAt.HasValue)
            {
                campaign.RecurrenceStatus = CertificationCampaignRecurrenceStatuses.Completed;
                campaign.EndDate = run.FinishedAt;
                campaign.Status = CertificationCampaignStatuses.PendingVerification;
            }
            else
            {
                campaign.Status = campaign.RecurrenceStatus switch
                {
                    CertificationCampaignRecurrenceStatuses.Active => CertificationCampaignStatuses.Scheduled,
                    CertificationCampaignRecurrenceStatuses.Paused => CertificationCampaignStatuses.Paused,
                    CertificationCampaignRecurrenceStatuses.Cancelled => CertificationCampaignStatuses.Cancelled,
                    _ => CertificationCampaignStatuses.PendingVerification
                };
            }
        }
        else if (run.TriggerSource != CertificationExecutionSources.ManualAdditional)
        {
            campaign.Status = CertificationCampaignStatuses.PendingVerification;
        }

        return new CertificationCampaignEvent
        {
            CertificationCampaignId = campaign.Id,
            CertificationCampaignRun = run,
            Stage = run.EvidenceStatus == CertificationEvidenceStatuses.Complete
                ? "EvaluationCompleted"
                : "EvaluationCompletedWithIncidents",
            Level = run.EvidenceStatus == CertificationEvidenceStatuses.Complete
                ? "Information"
                : "Warning",
            Message = run.EvidenceStatus == CertificationEvidenceStatuses.None
                ? $"Evaluación técnica finalizada sin evidencia disponible: {run.NotEvaluableCount} ítems quedaron no evaluables. La ejecución quedó pendiente de verificación."
                : $"Evaluación técnica finalizada: {run.EvaluatedCount} {(run.EvaluatedCount == 1 ? "ítem evaluado" : "ítems evaluados")}, {run.NotEvaluableCount} no evaluables, {run.CompliantCount} conformes y {accessDeviations.Count} desvíos. La ejecución quedó pendiente de verificación.",
            DetailsJson = run.SummaryJson
        };
    }

    private static int Count(
        IReadOnlyList<CertificationEvaluation> values,
        string result
    )
    {
        return values.Count(value =>
            value.AccessComparisonResult == result);
    }
}
