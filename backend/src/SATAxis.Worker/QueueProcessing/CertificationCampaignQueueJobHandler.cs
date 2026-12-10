using SATAxis.Application.Certification;

using SATAxis.Application.Abstractions;
using System.Text.Json;

namespace SATAxis.Worker.QueueProcessing;

public sealed class CertificationCampaignQueueJobHandler : IExecutionQueueJobHandler
{
    private readonly ICertificationCampaignApplicationService _campaigns;
    private readonly IExecutionQueueService? _queue;

    public CertificationCampaignQueueJobHandler(
        ICertificationCampaignApplicationService campaigns, IExecutionQueueService? queue = null
    )
    {
        _campaigns = campaigns;
        _queue = queue;
    }

    public bool IsFallback => false;

    public bool CanHandle(
        string jobType
    )
    {
        return string.Equals(jobType, CertificationCampaignQueueJobTypes.Execute, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, CertificationCampaignQueueJobTypes.RetryFailedSources, StringComparison.OrdinalIgnoreCase)
               || string.Equals(jobType, CertificationCampaignQueueJobTypes.RemediateRun, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<object> HandleAsync(
        ExecutionQueueJobContext context,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await HandleCoreAsync(context, cancellationToken);
        }
        catch (CertificationExecutionControlRequestedException ex)
        {
            throw new ExecutionQueueControlRequestedException(ex.Message, ex.Cancelled);
        }
    }

    private async Task<object> HandleCoreAsync(ExecutionQueueJobContext context, CancellationToken cancellationToken)
    {
        if (string.Equals(context.Item.JobType, CertificationCampaignQueueJobTypes.RetryFailedSources, StringComparison.OrdinalIgnoreCase))
        {
            var runText = context.Payload.GetString("runId", string.Empty);
            if (!Guid.TryParse(runText, out var runId))
            {
                throw new InvalidOperationException("El trabajo batch no contiene un runId válido.");
            }

            await context.UpdateProgressAsync(context.Item.ProgressPercent, 0, 0,
                "Reintentando únicamente las fuentes de evidencia fallidas", cancellationToken);
            await context.EnsureCanContinueAsync(cancellationToken);
            var retryResult = await context.RunWithCancellationControlAsync(
                token => _campaigns.RetryFailedSourcesAsync(runId, "WindowsService", token, context.Item.PublicId,
                    (progress, progressToken) => ReportProgressAsync(context, progress, progressToken)), cancellationToken);
            await context.UpdateProgressAsync(CertificationCampaignProgressPolicy.ViewPrepared,
                CertificationCampaignProgressPolicy.FinalizationSteps, CertificationCampaignProgressPolicy.FinalizationSteps,
                $"Reintento finalizado: {retryResult.Run.AvailableEvidenceSourceCount} fuentes disponibles y {retryResult.Run.UnavailableEvidenceSourceCount} con incidencias",
                cancellationToken);
            return retryResult.Run;
        }

        if (string.Equals(context.Item.JobType, CertificationCampaignQueueJobTypes.RemediateRun, StringComparison.OrdinalIgnoreCase))
        {
            var runText = context.Payload.GetString("runId", string.Empty);
            if (!Guid.TryParse(runText, out var runId))
            {
                throw new InvalidOperationException("El trabajo batch no contiene un runId válido.");
            }

            await context.UpdateProgressAsync(CertificationCampaignProgressPolicy.NotStarted, 0, 1,
                "Cargando tareas de remediación de la certificación", cancellationToken);
            await context.EnsureCanContinueAsync(cancellationToken);
            using var payload = JsonDocument.Parse(context.Payload.Raw);
            var taskIds = payload.RootElement.TryGetProperty("taskIds", out var ids) ? ids.Deserialize<Guid[]>() : null;
            var remediation = await _campaigns.RemediateRunAsync(runId, "WindowsService", cancellationToken, _queue, context.Item.Id, taskIds);
            await context.UpdateProgressAsync(90, remediation.TotalTasks, remediation.TotalTasks,
                $"Remediación procesada: {remediation.Queued} encoladas, {remediation.PendingReason} pendientes de Motivo, {remediation.PendingApproval} pendientes de aprobación y {remediation.Failed} con error",
                cancellationToken);
            return remediation;
        }

        var campaignText = context.Payload.GetString("campaignId", string.Empty);
        if (!Guid.TryParse(campaignText, out var campaignId))
        {
            throw new InvalidOperationException("El trabajo batch no contiene un campaignId válido.");
        }

        await context.UpdateProgressAsync(context.Item.ProgressPercent, 0, 0,
            "Evaluación iniciada", cancellationToken);
        await context.EnsureCanContinueAsync(cancellationToken);
        var scheduledOccurrenceText = context.Payload.GetString("scheduledOccurrenceAt", string.Empty);
        var recurrenceRevision = context.Payload.GetLong("recurrenceRevision");
        var result = !string.IsNullOrWhiteSpace(scheduledOccurrenceText)
            ? DateTimeOffset.TryParse(scheduledOccurrenceText, out var scheduledOccurrenceAt) && recurrenceRevision is > 0 and <= int.MaxValue
                ? await context.RunWithCancellationControlAsync(
                    token => _campaigns.ExecuteRecurringAsync(campaignId, scheduledOccurrenceAt, (int)recurrenceRevision,
                        "WindowsService", token, context.Item.PublicId,
                        (progress, progressToken) => ReportProgressAsync(context, progress, progressToken)), cancellationToken)
                : throw new InvalidOperationException("El trabajo recurrente no contiene una ocurrencia y revisión válidas.")
            : await context.RunWithCancellationControlAsync(
                token => _campaigns.ExecuteAsync(campaignId, context.Payload.GetBool("manualAdditional", false)
                    ? SATAxis.Application.Certification.CertificationExecutionSources.ManualAdditional : "WindowsService", token, context.Item.PublicId,
                    (progress, progressToken) => ReportProgressAsync(context, progress, progressToken)), cancellationToken);
        return result.Run;
    }

    private static async Task ReportProgressAsync(ExecutionQueueJobContext context,
        CertificationCampaignExecutionProgress progress, CancellationToken cancellationToken)
    {
        if (progress.IsResultCommitted)
        {
            context.MarkAuthoritativeResultCommitted();
            return;
        }
        await context.UpdateProgressAsync(Math.Max(context.Item.ProgressPercent, progress.Percent),
            progress.Current, progress.Total, progress.Message, cancellationToken);
        if (!progress.IsSafeCheckpoint) return;
        try
        {
            await context.EnsureCanContinueAsync(cancellationToken);
        }
        catch (ExecutionQueueControlRequestedException ex)
        {
            throw new CertificationExecutionControlRequestedException(ex.Message, ex.Cancelled);
        }
    }
}
