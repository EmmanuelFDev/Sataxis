using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchCampaignControlReader;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchRecurrenceProjector;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchRecurrenceControlService
{
    private readonly IApplicationDataSession _db;
    private readonly ISystemTimeZoneProvider _systemTimeZone;
    private readonly ICurrentSysUserService _currentSysUser;
    private readonly CertificationWorkbenchCampaignAccessService _campaignAccessService;
    private readonly CertificationWorkbenchCampaignQueueService _campaignQueueService;

    internal CertificationWorkbenchRecurrenceControlService(
        IApplicationDataSession db,
        ISystemTimeZoneProvider systemTimeZone,
        ICurrentSysUserService currentSysUser,
        CertificationWorkbenchCampaignAccessService campaignAccessService,
        CertificationWorkbenchCampaignQueueService campaignQueueService
    )
    {
        _db = db;
        _systemTimeZone = systemTimeZone;
        _currentSysUser = currentSysUser;
        _campaignAccessService = campaignAccessService;
        _campaignQueueService = campaignQueueService;
    }

    internal async Task<UseCaseResponse> PauseAsync(
        Guid id,
        JsonElement payload,
        CancellationToken cancellationToken,
        Func<CertificationCampaign, CancellationToken, Task<UseCaseResponse?>>? beforeApply = null
    )
    {
        var request = ReadCampaignControlRequest(
            payload,
            "Falta la versión de la campaña. Actualizá el listado antes de pausar."
        );
        if (request.Error is not null)
        {
            return request.Error;
        }

        var reason = request.Reason ?? string.Empty;
        var expectedRowVersion = request.ExpectedRowVersion!;
        var response = await _db.ExecuteTransactionAsync(
            async ct =>
            {
                var managedCampaign = await _campaignAccessService.LoadManagedCampaignAsync(
                    id,
                    ct
                );
                if (managedCampaign.Error is not null)
                {
                    return managedCampaign.Error;
                }

                var campaign = managedCampaign.Campaign!;
                if (!string.Equals(
                    campaign.RecurrenceStatus,
                    CertificationCampaignRecurrenceStatuses.Active,
                    StringComparison.OrdinalIgnoreCase
                ))
                {
                    return UseCaseResponse.Conflict("Sólo se puede pausar una recurrencia activa.");
                }

                if (!MatchesExpectedRowVersion(
                    campaign,
                    expectedRowVersion
                ))
                {
                    return UseCaseResponse.Conflict("La campaña fue modificada por otro usuario. Actualizá el listado antes de pausar.");
                }
                if (beforeApply is not null && await beforeApply(campaign, ct) is { } proposal) return proposal;

                var cancelledJobs = await _campaignQueueService.CancelPendingRecurringJobsAsync(
                    campaign.Id,
                    reason,
                    ct
                );
                campaign.RecurrenceStatus = CertificationCampaignRecurrenceStatuses.Paused;
                campaign.Status = CertificationCampaignStatuses.Paused;
                campaign.UpdatedAt = DateTimeOffset.UtcNow;
                _db.Update(campaign);
                _db.Add(new CertificationCampaignEvent
                {
                    CertificationCampaignId = campaign.Id,
                    Stage = "RecurrencePaused",
                    Level = "Information",
                    Message = $"Recurrencia pausada{ReasonSuffix(reason)}",
                    DetailsJson = JsonSerializer.Serialize(new
                    {
                        actor = _currentSysUser.Username,
                        correlationId = _currentSysUser.CorrelationId,
                        reason,
                        cancelledJobs,
                        recurrence = RecurrenceSnapshot(campaign)
                    })
                });
                await _db.SaveChangesAsync(ct);
                return UseCaseResponse.Ok(new
                {
                    message = "La recurrencia quedó pausada. Las ejecuciones históricas no fueron modificadas.",
                    campaign = RecurrenceCampaignResponse(campaign),
                    cancelledJobs
                });
            },
            cancellationToken
        );


        return response;
    }

    internal async Task<UseCaseResponse> ResumeAsync(
        Guid id,
        JsonElement payload,
        CancellationToken cancellationToken,
        Func<CertificationCampaign, CancellationToken, Task<UseCaseResponse?>>? beforeApply = null
    )
    {
        var request = ReadCampaignControlRequest(
            payload,
            "Falta la versión de la campaña. Actualizá el listado antes de reanudar."
        );
        if (request.Error is not null)
        {
            return request.Error;
        }

        var reason = request.Reason ?? string.Empty;
        var expectedRowVersion = request.ExpectedRowVersion!;
        var response = await _db.ExecuteTransactionAsync(
            async ct =>
            {
                var managedCampaign = await _campaignAccessService.LoadManagedCampaignAsync(
                    id,
                    ct
                );
                if (managedCampaign.Error is not null)
                {
                    return managedCampaign.Error;
                }

                var campaign = managedCampaign.Campaign!;
                if (!string.Equals(
                    campaign.RecurrenceStatus,
                    CertificationCampaignRecurrenceStatuses.Paused,
                    StringComparison.OrdinalIgnoreCase
                ))
                {
                    return UseCaseResponse.Conflict("Sólo se puede reanudar una recurrencia pausada.");
                }

                if (!MatchesExpectedRowVersion(
                    campaign,
                    expectedRowVersion
                ))
                {
                    return UseCaseResponse.Conflict("La campaña fue modificada por otro usuario. Actualizá el listado antes de reanudar.");
                }

                if (beforeApply is not null && await beforeApply(campaign, ct) is { } proposal) return proposal;

                var definition = CertificationWorkbenchRecurrenceDefinitionFactory.FromCampaign(campaign);
                var systemTimeZone = await _systemTimeZone.GetAsync(ct);
                var firstSequence = campaign.RecurrenceGeneratedOccurrences + 1;
                var dueWindow = CertificationRecurrenceSchedule.GetDueWindow(
                    definition,
                    firstSequence,
                    DateTimeOffset.UtcNow,
                    systemTimeZone
                );
                var ignoredWhilePaused = dueWindow.LatestDue is null
                    ? 0
                    : dueWindow.LatestDue.SequenceNumber - firstSequence + 1;
                var next = dueWindow.Next;
                campaign.RecurrenceGeneratedOccurrences += ignoredWhilePaused;
                campaign.NextOccurrenceAt = next?.OccursAtUtc;
                campaign.RecurrenceStatus = next is null
                    ? CertificationCampaignRecurrenceStatuses.Completed
                    : CertificationCampaignRecurrenceStatuses.Active;
                campaign.Status = next is null
                    ? CertificationCampaignStatuses.PendingVerification
                    : CertificationCampaignStatuses.Scheduled;
                campaign.StartDate = next?.OccursAtUtc;
                campaign.EndDate = next is null
                    ? DateTimeOffset.UtcNow
                    : null;
                campaign.UpdatedAt = DateTimeOffset.UtcNow;
                _db.Update(campaign);
                _db.Add(new CertificationCampaignEvent
                {
                    CertificationCampaignId = campaign.Id,
                    Stage = next is null
                        ? "RecurrenceCompleted"
                        : "RecurrenceResumed",
                    Level = "Information",
                    Message = next is null
                        ? $"La recurrencia no tenía más ocurrencias vigentes al reanudarla{ReasonSuffix(reason)}"
                        : $"Recurrencia reanudada. Próxima ocurrencia: {next.OccursAtUtc:u}{ReasonSuffix(reason)}",
                    DetailsJson = JsonSerializer.Serialize(new
                    {
                        actor = _currentSysUser.Username,
                        correlationId = _currentSysUser.CorrelationId,
                        reason,
                        ignoredWhilePaused,
                        recurrence = RecurrenceSnapshot(campaign)
                    })
                });
                await _db.SaveChangesAsync(ct);
                return UseCaseResponse.Ok(new
                {
                    message = next is null
                        ? "La recurrencia finalizó porque ya no tenía ocurrencias vigentes."
                        : "La recurrencia fue reanudada desde la próxima fecha futura.",
                    campaign = RecurrenceCampaignResponse(campaign),
                    ignoredWhilePaused
                });
            },
            cancellationToken
        );


        return response;
    }

    internal async Task<UseCaseResponse> CancelAsync(
        Guid id,
        JsonElement payload,
        CancellationToken cancellationToken,
        Func<CertificationCampaign, CancellationToken, Task<UseCaseResponse?>>? beforeApply = null
    )
    {
        var request = ReadCampaignControlRequest(
            payload,
            "Falta la versión de la campaña. Actualizá el listado antes de cancelar."
        );
        if (request.Error is not null)
        {
            return request.Error;
        }

        var reason = request.Reason ?? string.Empty;
        var expectedRowVersion = request.ExpectedRowVersion!;
        var response = await _db.ExecuteTransactionAsync(
            async ct =>
            {
                var managedCampaign = await _campaignAccessService.LoadManagedCampaignAsync(
                    id,
                    ct
                );
                if (managedCampaign.Error is not null)
                {
                    return managedCampaign.Error;
                }

                var campaign = managedCampaign.Campaign!;
                if (!string.Equals(
                        campaign.RecurrenceStatus,
                        CertificationCampaignRecurrenceStatuses.Active,
                        StringComparison.OrdinalIgnoreCase
                    )
                    && !string.Equals(
                        campaign.RecurrenceStatus,
                        CertificationCampaignRecurrenceStatuses.Paused,
                        StringComparison.OrdinalIgnoreCase
                    ))
                {
                    return UseCaseResponse.Conflict("La campaña no tiene una recurrencia activa o pausada para cancelar.");
                }

                if (!MatchesExpectedRowVersion(
                    campaign,
                    expectedRowVersion
                ))
                {
                    return UseCaseResponse.Conflict("La campaña fue modificada por otro usuario. Actualizá el listado antes de cancelar.");
                }
                if (beforeApply is not null && await beforeApply(campaign, ct) is { } proposal) return proposal;

                var cancelledJobs = await _campaignQueueService.CancelPendingRecurringJobsAsync(
                    campaign.Id,
                    reason,
                    ct
                );
                campaign.RecurrenceStatus = CertificationCampaignRecurrenceStatuses.Cancelled;
                campaign.NextOccurrenceAt = null;
                campaign.Status = CertificationCampaignStatuses.Cancelled;
                campaign.EndDate = DateTimeOffset.UtcNow;
                campaign.UpdatedAt = DateTimeOffset.UtcNow;
                _db.Update(campaign);
                _db.Add(new CertificationCampaignEvent
                {
                    CertificationCampaignId = campaign.Id,
                    Stage = "RecurrenceCancelled",
                    Level = "Information",
                    Message = $"Recurrencia cancelada sin modificar ejecuciones anteriores{ReasonSuffix(reason)}",
                    DetailsJson = JsonSerializer.Serialize(new
                    {
                        actor = _currentSysUser.Username,
                        correlationId = _currentSysUser.CorrelationId,
                        reason,
                        cancelledJobs,
                        recurrence = RecurrenceSnapshot(campaign)
                    })
                });
                await _db.SaveChangesAsync(ct);
                return UseCaseResponse.Ok(new
                {
                    message = "La recurrencia fue cancelada. Las ejecuciones anteriores permanecen inmutables.",
                    campaign = RecurrenceCampaignResponse(campaign),
                    cancelledJobs
                });
            },
            cancellationToken
        );


        return response;
    }
}
