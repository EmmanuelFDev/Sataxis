using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private async Task<EnqueueExecutionRequest> PopulateCertificationRunReferenceAsync(
        EnqueueExecutionRequest request, CancellationToken cancellationToken)
    {
        if (request.InternalEntityId.HasValue || request.EntityType != nameof(CertificationCampaignRun)
            || request.JobType is not (CertificationCampaignQueueJobTypes.RetryFailedSources or CertificationCampaignQueueJobTypes.RemediateRun))
            return request;
        using var payload = JsonDocument.Parse(request.PayloadJson);
        if (payload.RootElement.ValueKind != JsonValueKind.Object
            || !payload.RootElement.TryGetProperty("runId", out var runElement)
            || runElement.ValueKind != JsonValueKind.String || !runElement.TryGetGuid(out var runId))
            throw new ValidationException("El trabajo debe indicar una ejecución de certificación válida.");
        var internalId = await _db.CertificationCampaignRuns.AsNoTracking()
            .Where(run => run.PublicId == runId).Select(run => (long?)run.Id).SingleOrDefaultAsync(cancellationToken);
        if (!internalId.HasValue) throw new ValidationException("No se encontró la ejecución de certificación indicada.");
        return request with { InternalEntityId = internalId.Value };
    }

    private async Task<CertificationCampaignRun?> FindCertificationRunAsync(ExecutionQueueItem item, CancellationToken cancellationToken)
    {
        if (!CertificationCampaignQueueJobTypes.IsEvaluation(item.JobType)) return null;
        var marker = $"\"executionQueueItemPublicId\":\"{item.PublicId:D}\"";
        return await (from run in _db.CertificationCampaignRuns
                      join entry in _db.CertificationCampaignEvents on run.Id equals entry.CertificationCampaignRunId
                      where entry.Stage == "EvaluationStarted" && entry.DetailsJson.Contains(marker)
                      select run).OrderByDescending(run => run.Id).FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<CompleteExecutionQueueItemRequest?> PreserveCertificationOutcomeDuringControlAsync(
        ExecutionQueueItem item, CompleteExecutionQueueItemRequest request, CancellationToken cancellationToken)
    {
        if (!item.CancelRequested && !item.PauseRequested && request.ErrorCode != "EXECUTION_CONTROL_REQUESTED") return null;
        var run = await FindCertificationRunAsync(item, cancellationToken);
        if (run?.Status is not (CertificationCampaignRunStatuses.PendingVerification or CertificationCampaignRunStatuses.Verified)) return null;
        return request.Success ? request : new CompleteExecutionQueueItemRequest(true,
            JsonSerializer.Serialize(new { runId = run.PublicId, run.RunNumber, run.Status,
                message = "La ejecución ya tiene un resultado confirmado." }), string.Empty);
    }

    private async Task ReconcileCancelledCertificationAsync(ExecutionQueueItem item, CancellationToken cancellationToken)
    {
        if (item.Status != ExecutionQueueStatuses.Cancelled) return;
        var run = await FindCertificationRunAsync(item, cancellationToken);
        if (run is null) return;
        var campaign = await _db.CertificationCampaigns.SingleAsync(x => x.Id == run.CertificationCampaignId, cancellationToken);
        var message = "Se canceló la ejecución de certificación.";
        if (!CertificationRunInterruptionState.Apply(run, campaign, CertificationCampaignRunStatuses.Cancelled,
                message, DateTimeOffset.UtcNow)) return;
        _db.CertificationCampaignEvents.Add(new CertificationCampaignEvent
        {
            CertificationCampaignId = campaign.Id,
            CertificationCampaignRunId = run.Id,
            Stage = "EvaluationCancelled",
            Level = "Information",
            Message = message,
            DetailsJson = JsonSerializer.Serialize(new { executionQueueItemPublicId = item.PublicId, reason = item.CancelReason })
        });
    }
}
