using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class CertificationWorkbenchApplicationService
{
    public Task<UseCaseResponse> PauseRunAsync(Guid runId, CertificationRunControlRequest request, CancellationToken cancellationToken = default)
        => ControlRunAsync(runId, request, "pause", cancellationToken);

    public Task<UseCaseResponse> ResumeRunAsync(Guid runId, CertificationRunControlRequest request, CancellationToken cancellationToken = default)
        => ControlRunAsync(runId, request, "resume", cancellationToken);

    public Task<UseCaseResponse> CancelRunAsync(Guid runId, CertificationRunControlRequest request, CancellationToken cancellationToken = default)
        => ControlRunAsync(runId, request, "cancel", cancellationToken);

    private async Task<UseCaseResponse> ControlRunAsync(Guid runId, CertificationRunControlRequest request,
        string action, CancellationToken cancellationToken)
    {
        var run = await _db.Query<CertificationCampaignRun>().SingleOrDefaultAsync(x => x.PublicId == runId, cancellationToken);
        if (run is null) return UseCaseResponse.NotFound();
        var campaign = await _db.Query<CertificationCampaign>().SingleOrDefaultAsync(x => x.Id == run.CertificationCampaignId, cancellationToken);
        if (campaign is null) return UseCaseResponse.NotFound();
        var authorizationError = await _campaignAccessService.ValidateManageAccessAsync(campaign, cancellationToken);
        if (authorizationError is not null) return authorizationError;
        if (run.Status is not (CertificationCampaignRunStatuses.Running or CertificationCampaignRunStatuses.Paused))
            return UseCaseResponse.Conflict("La ejecución ya terminó. Actualizá la lista para consultar su resultado.");
        if (string.IsNullOrWhiteSpace(request.RowVersion))
            return UseCaseResponse.BadRequest("Falta la versión de la campaña. Actualizá la lista antes de continuar.");
        byte[] rowVersion;
        try { rowVersion = Convert.FromBase64String(request.RowVersion); }
        catch (FormatException) { return UseCaseResponse.BadRequest("La versión de la campaña no es válida."); }
        if (!rowVersion.AsSpan().SequenceEqual(campaign.RowVersion))
            return UseCaseResponse.Conflict("La campaña fue modificada. Actualizá la lista antes de continuar.");
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 4000)
            return UseCaseResponse.BadRequest("Ingresá un motivo de hasta 4000 caracteres.");

        var startedJson = await _db.Query<CertificationCampaignEvent>()
            .Where(x => x.CertificationCampaignRunId == run.Id && x.Stage == "EvaluationStarted")
            .OrderByDescending(x => x.Id).Select(x => x.DetailsJson).FirstOrDefaultAsync(cancellationToken);
        if (startedJson is null) return UseCaseResponse.Conflict("La ejecución no tiene un trabajo asociado que pueda controlarse.");
        using var started = JsonDocument.Parse(startedJson);
        if (!started.RootElement.TryGetProperty("executionQueueItemPublicId", out var queueIdElement)
            || queueIdElement.ValueKind != JsonValueKind.String
            || !queueIdElement.TryGetGuid(out var queueId))
            return UseCaseResponse.Conflict("La ejecución no tiene un trabajo asociado que pueda controlarse.");
        var item = await _db.Query<ExecutionQueueItem>().AsNoTracking().SingleOrDefaultAsync(
            x => x.PublicId == queueId
                && ((x.EntityType == nameof(CertificationCampaign) && x.EntityId == campaign.Id)
                    || (x.EntityType == nameof(CertificationCampaignRun)
                        && _db.Query<CertificationCampaignRun>().Any(source => source.Id == x.EntityId
                            && source.CertificationCampaignId == campaign.Id))), cancellationToken);
        if (item is null || !CertificationCampaignQueueJobTypes.IsEvaluation(item.JobType))
            return UseCaseResponse.Conflict("El trabajo asociado a esta ejecución ya no está disponible.");

        try
        {
            var reason = request.Reason.Trim();
            var result = action switch
            {
                "pause" => await _queue.PauseByInternalIdAsync(item.Id, reason, cancellationToken),
                "resume" => await _queue.ResumeByInternalIdAsync(item.Id, reason, cancellationToken),
                _ => await _queue.CancelByInternalIdAsync(item.Id, reason, cancellationToken)
            };
            if (result is null) return UseCaseResponse.NotFound();
            var message = result.Status == ExecutionQueueStatuses.Completed
                ? "La ejecución ya había finalizado. Se conservó su resultado confirmado."
                : action switch
            {
                "pause" => "Se solicitó la pausa. Se aplicará al terminar la fase actual.",
                "resume" => "La ejecución quedó en espera para continuar con su alcance y evidencia guardados.",
                _ when result.Status == ExecutionQueueStatuses.Running => "Se solicitó la cancelación de la ejecución.",
                _ => "Se canceló la ejecución. Su historial y evidencia se conservan."
            };
            return UseCaseResponse.Ok(new { message, runId, queueItemId = queueId, result.Status });
        }
        catch (InvalidOperationException ex)
        {
            return UseCaseResponse.Conflict(ex.Message);
        }
    }
}
