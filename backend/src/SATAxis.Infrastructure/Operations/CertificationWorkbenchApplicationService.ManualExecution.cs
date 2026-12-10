using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchPayloadReader;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class CertificationWorkbenchApplicationService
{
    private async Task<UseCaseResponse> ExecuteAdditionalRunAsync(CertificationCampaign campaign, JsonElement body,
        CertificationWorkbenchCampaignQueueService queue, CertificationWorkbenchCampaignSchedulingScopeValidator scopeValidator,
        Func<CertificationCampaign, CancellationToken, Task<UseCaseResponse?>>? beforeApply, CancellationToken ct)
    {
        if (campaign.Status == CertificationCampaignStatuses.Draft)
            return UseCaseResponse.Conflict("Finalice el borrador antes de solicitar una ejecución adicional.");
        if (StringProp(body, "rowVersion") != Convert.ToBase64String(campaign.RowVersion))
            return UseCaseResponse.Conflict("La Campaña cambió después de solicitar la ejecución manual.");
        if (await queue.IsPausedAsync(ct))
            return UseCaseResponse.Conflict("El servicio de procesos batch está pausado. Reactívelo antes de ejecutar la Campaña.");
        if (await queue.HasRunningExecutionJobAsync(campaign.Id, ct)
            || await _db.QueryAll<CertificationCampaignRun>().AnyAsync(x => x.CertificationCampaignId == campaign.Id
                && (x.Status == CertificationCampaignRunStatuses.Running || x.Status == CertificationCampaignRunStatuses.Paused), ct)
            || (await queue.LoadPendingExecutionJobsAsync(campaign.Id, ct)).Any(x => x.AvailableAt <= DateTimeOffset.UtcNow))
            return UseCaseResponse.Conflict("La Campaña ya tiene una ejecución inmediata pendiente o en curso.");
        var validation = await scopeValidator.ValidateAsync(campaign,
            "No hay conectores activos para el alcance aprobado de la Campaña.", ct);
        if (validation.Error is not null) return validation.Error;
        if (beforeApply is not null && await beforeApply(campaign, ct) is { } proposal) return proposal;
        var job = await queue.EnqueueAsync(campaign, validation.Scope!, DateTimeOffset.UtcNow,
            "CertificationManualAdditional", ct, manualAdditional: true);
        return UseCaseResponse.Accepted(new
        {
            message = "Se registró la ejecución manual adicional. La programación conserva su fecha, pausa o cancelación.",
            job = new { id = job.PublicId, job.Status, job.AvailableAt }, queueItem = job
        });
    }
}
