using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private Task<ExecutionQueueItemDto?> CancelPendingCertificationAsync(long id, string reason, CancellationToken ct)
        => SataxisEfTransaction.ExecuteAsync<ExecutionQueueItemDto?>(_db, async token =>
        {
            // Volver a leer dentro de la unidad atómica: el Worker puede haber tomado el trabajo.
            var item = await _db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync(x => x.Id == id && !x.IsDeleted, token);
            await _db.Entry(item).ReloadAsync(token);
            if (item.Status == ExecutionQueueStatuses.Cancelled) return ToDto(item);
            if (item.Status is not (ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Scheduled
                    or ExecutionQueueStatuses.Retry or ExecutionQueueStatuses.Paused) || item.Attempts > 0)
                throw new InvalidOperationException("La certificación ya inició su ejecución. Recargue el trabajo y utilice la cancelación de la ejecución activa.");
            if (await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                .AnyAsync(x => !x.IsDeleted && x.ParentExecutionQueueItemId == item.Id, token))
                throw new InvalidOperationException("El trabajo conserva ejecuciones hijas. Revise su evidencia antes de cancelar la certificación.");
            var campaign = await _db.CertificationCampaigns.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == item.EntityId && !x.IsDeleted, token)
                ?? throw new InvalidOperationException("No se encontró la campaña del trabajo. No se puede cancelar sin conservar su estado.");
            await _db.Entry(campaign).ReloadAsync(token);
            var otherActive = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
                && x.Id != item.Id && x.EntityType == nameof(CertificationCampaign) && x.EntityId == campaign.Id
                && x.JobType == CertificationCampaignQueueJobTypes.Execute && UnfinishedQueueStatuses.Contains(x.Status), token);
            if (otherActive)
                throw new InvalidOperationException("La campaña tiene otra ejecución activa. Revise sus trabajos antes de cancelar.");
            var now = DateTimeOffset.UtcNow;
            var normalizedReason = Normalize(reason, "Cancelado desde UI");
            var recurring = !string.IsNullOrWhiteSpace(campaign.RecurrenceFrequency);
            if (!recurring)
            {
                campaign.Status = CertificationCampaignStatuses.Cancelled;
                campaign.EndDate = now;
                campaign.UpdatedAt = now;
            }
            // Una ocurrencia cancelada no cancela ni reprograma la recurrencia.
            item.Status = ExecutionQueueStatuses.Cancelled;
            item.CancelRequested = true;
            item.CancelRequestedAt = now;
            item.CancelReason = normalizedReason;
            item.FinishedAt = now;
            item.ProgressMessage = "Certificación cancelada antes de iniciar su ejecución.";
            item.LastProgressAt = now;
            item.LockedUntil = null;
            item.LockedByWorkerName = string.Empty;
            item.WaitingForExecutionQueueItemId = null;
            item.WaitingForResource = string.Empty;
            item.WaitingReasonCode = string.Empty;
            _db.CertificationCampaignEvents.Add(new CertificationCampaignEvent
            {
                CertificationCampaignId = campaign.Id, Stage = "Cancelled", Level = "Information",
                Message = $"Trabajo de certificación cancelado antes de iniciar. Motivo: {normalizedReason}.",
                DetailsJson = System.Text.Json.JsonSerializer.Serialize(new { queueItemId = item.PublicId, recurring })
            });
            await AddLogAsync(item.Id, "Warning", "Trabajo cancelado.", normalizedReason, token);
            await _db.SaveChangesAsync(token);
            if (_audit is not null)
                await _audit.WriteAsync("CertificationCampaignExecutionCancelled", nameof(CertificationCampaign), campaign.PublicId,
                    newValues: new { queueItemId = item.PublicId, item.Status, campaignStatus = campaign.Status, recurring },
                    justification: normalizedReason, cancellationToken: token);
            return ToDto(item);
        }, ct);
}
