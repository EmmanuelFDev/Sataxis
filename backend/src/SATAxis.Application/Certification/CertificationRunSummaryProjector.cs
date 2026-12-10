using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Certification;

public static class CertificationRunSummaryProjector
{
    public static CertificationCampaignRunSummary Project(
        CertificationCampaignRun run,
        Guid campaignPublicId,
        string campaignName,
        int accessCount,
        int incidentCount,
        int compliantAccessCount,
        string campaignCode = ""
    )
        => Project(new CertificationRunSummarySource
        {
            PublicId = run.PublicId,
            RunNumber = run.RunNumber,
            Status = run.Status,
            StartedAt = run.StartedAt,
            FinishedAt = run.FinishedAt,
            TotalItems = run.TotalItems,
            CompliantCount = run.CompliantCount,
            MissingCount = run.MissingCount,
            ExcessCount = run.ExcessCount,
            OrphanCount = run.OrphanCount,
            ForbiddenCount = run.ForbiddenCount,
            RemediationCount = run.RemediationCount,
            EvaluationVersion = run.EvaluationVersion,
            ErrorMessage = run.ErrorMessage,
            EvaluatedCount = run.EvaluatedCount,
            NotEvaluableCount = run.NotEvaluableCount,
            EvidenceStatus = run.EvidenceStatus,
            AvailableEvidenceSourceCount = run.AvailableEvidenceSourceCount,
            UnavailableEvidenceSourceCount = run.UnavailableEvidenceSourceCount,
            SystemTimeZoneIdSnapshot = run.SystemTimeZoneIdSnapshot,
            VerifiedAt = run.VerifiedAt,
            VerificationComment = run.VerificationComment,
            RowVersion = run.RowVersion,
            ScheduledOccurrenceAt = run.ScheduledOccurrenceAt,
            RecurrenceRevision = run.RecurrenceRevision,
            ScopeSnapshotJson = run.ScopeSnapshotJson,
            SummaryJson = run.SummaryJson,
        }, campaignPublicId, campaignName, accessCount, incidentCount, compliantAccessCount, campaignCode);

    public static CertificationCampaignRunSummary Project(
        CertificationRunSummarySource run, Guid campaignPublicId, string campaignName,
        int accessCount, int incidentCount, int compliantAccessCount, string campaignCode = "")
    {
        int? deviations = null;
        try { deviations = JsonSerializer.Deserialize<RunDetectionSummary>(run.SummaryJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })?.AccessDeviations; }
        catch (JsonException) { /* Un resumen inválido no permite afirmar una cantidad. */ }
        var deviationText = deviations.HasValue ? $" y {deviations.Value} desvíos detectados" : string.Empty;
        return new CertificationCampaignRunSummary(
            run.PublicId,
            campaignPublicId,
            campaignName,
            run.RunNumber,
            run.Status,
            run.StartedAt,
            run.FinishedAt,
            run.TotalItems,
            run.CompliantCount,
            run.MissingCount,
            run.ExcessCount,
            run.OrphanCount,
            run.ForbiddenCount,
            run.RemediationCount,
            run.EvaluationVersion,
            run.Status switch
            {
                CertificationCampaignRunStatuses.PendingVerification =>
                    $"Pendiente de verificación: {run.EvaluatedCount} ítems evaluados, {run.NotEvaluableCount} no evaluables{deviationText}.",
                CertificationCampaignRunStatuses.Verified =>
                    $"Verificada: {run.EvaluatedCount} ítems evaluados, {run.NotEvaluableCount} no evaluables{deviationText}.",
                _ => run.ErrorMessage
            },
            run.EvaluatedCount,
            run.NotEvaluableCount,
            run.EvidenceStatus,
            run.AvailableEvidenceSourceCount,
            run.UnavailableEvidenceSourceCount,
            SystemTimeZoneId: run.SystemTimeZoneIdSnapshot,
            VerifiedAt: run.VerifiedAt,
            VerificationComment: run.VerificationComment,
            RowVersion: Convert.ToBase64String(run.RowVersion),
            ExecutionMode: ResolveExecutionMode(run),
            CampaignCode: campaignCode,
            Code: campaignCode,
            AccessCount: accessCount,
            IncidentCount: incidentCount,
            CompliantAccessCount: compliantAccessCount);
    }

    private sealed record RunDetectionSummary(int? AccessDeviations);

    private static string ResolveExecutionMode(CertificationRunSummarySource run)
    {
        if (run.ScheduledOccurrenceAt.HasValue || run.RecurrenceRevision.HasValue)
        {
            return CertificationSchedulingPolicy.Recurring;
        }

        try
        {
            using var document = JsonDocument.Parse(run.ScopeSnapshotJson);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("executionMode", out var property))
            {
                var value = property.GetString();
                if (string.Equals(value, CertificationSchedulingPolicy.ScheduleOnce, StringComparison.OrdinalIgnoreCase))
                {
                    return CertificationSchedulingPolicy.ScheduleOnce;
                }
                if (string.Equals(value, CertificationSchedulingPolicy.Recurring, StringComparison.OrdinalIgnoreCase))
                {
                    return CertificationSchedulingPolicy.Recurring;
                }
            }
        }
        catch (JsonException)
        {
            // Un snapshot histórico inválido se presenta como ejecución inmediata.
        }

        return CertificationSchedulingPolicy.RunNow;
    }
}
