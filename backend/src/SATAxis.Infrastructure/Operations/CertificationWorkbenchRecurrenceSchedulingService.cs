using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Querying;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchCampaignControlReader;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchCampaignProjector;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchPayloadReader;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchRecurrencePayloadMerger;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchRecurrenceProjector;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchRecurrenceState;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchRecurrenceSchedulingService
{
    private readonly IApplicationDataSession _db;
    private readonly ICurrentSysUserService _currentSysUser;
    private readonly CertificationWorkbenchRecurrenceRequestValidator _recurrenceRequestValidator;
    private readonly CertificationWorkbenchCampaignAccessService _campaignAccessService;
    private readonly CertificationWorkbenchCampaignQueueService _campaignQueueService;
    private readonly CertificationWorkbenchCampaignSchedulingScopeValidator _campaignSchedulingScopeValidator;

    internal CertificationWorkbenchRecurrenceSchedulingService(
        IApplicationDataSession db,
        ICurrentSysUserService currentSysUser,
        CertificationWorkbenchRecurrenceRequestValidator recurrenceRequestValidator,
        CertificationWorkbenchCampaignAccessService campaignAccessService,
        CertificationWorkbenchCampaignQueueService campaignQueueService,
        CertificationWorkbenchCampaignSchedulingScopeValidator campaignSchedulingScopeValidator
    )
    {
        _db = db;
        _currentSysUser = currentSysUser;
        _recurrenceRequestValidator = recurrenceRequestValidator;
        _campaignAccessService = campaignAccessService;
        _campaignQueueService = campaignQueueService;
        _campaignSchedulingScopeValidator = campaignSchedulingScopeValidator;
    }

    internal async Task<UseCaseResponse> ScheduleDraftAsync(
        CertificationCampaign campaign,
        JsonElement payload,
        CancellationToken cancellationToken,
        Func<CertificationCampaign, CancellationToken, Task<UseCaseResponse?>>? beforeApply = null
    )
    {
        var recurrenceRequest = await _recurrenceRequestValidator.ReadAsync(
            payload,
            "La fecha y hora de inicio de la recurrencia debe corresponder al minuto actual o ser futura.",
            cancellationToken,
            allowPastStart: true
        );
        if (recurrenceRequest.Error is not null)
        {
            return UseCaseResponse.BadRequest(recurrenceRequest.Error);
        }

        var definition = recurrenceRequest.Definition!;
        var firstOccurrence = recurrenceRequest.FirstOccurrence!;
        var expectedRowVersion = StringProp(
            payload,
            "rowVersion"
        );
        if (expectedRowVersion is null)
        {
            return UseCaseResponse.BadRequest("Falta la versión del borrador. Actualizá el listado antes de programar.");
        }

        try
        {
            var response = await _db.ExecuteTransactionAsync(
                async ct =>
                {
                    var mutationBlock = await _campaignQueueService.ValidateCampaignMutationAsync(
                        campaign.Id,
                        ct
                    );
                    if (mutationBlock is not null)
                    {
                        return mutationBlock;
                    }

                    if (string.Equals(
                        campaign.RecurrenceStatus,
                        CertificationCampaignRecurrenceStatuses.Active,
                        StringComparison.OrdinalIgnoreCase
                    ))
                    {
                        return SameRecurrence(
                            campaign,
                            definition
                        )
                            ? UseCaseResponse.Accepted(new
                            {
                                message = "La recurrencia ya estaba activa con la misma configuración. No se creó un duplicado.",
                                campaign = RecurrenceCampaignResponse(campaign)
                            })
                            : UseCaseResponse.Conflict("La campaña ya tiene una recurrencia activa. Usá Reprogramar para cambiar sólo sus ocurrencias futuras.");
                    }

                    if (!string.Equals(
                        campaign.Status,
                        CertificationCampaignStatuses.Draft,
                        StringComparison.OrdinalIgnoreCase
                    ))
                    {
                        return UseCaseResponse.Conflict("Sólo se puede iniciar una recurrencia desde una campaña en estado Borrador.");
                    }

                    if (!MatchesExpectedRowVersion(
                        campaign,
                        expectedRowVersion
                    ))
                    {
                        return UseCaseResponse.Conflict("La campaña fue modificada por otro usuario. Actualizá el listado antes de programar.");
                    }

                    if (!CertificationSchedulingPolicy.IsCurrentOrFutureUtcMinute(firstOccurrence.OccursAtUtc, DateTimeOffset.UtcNow))
                        return UseCaseResponse.BadRequest("El inicio de la recurrencia debe corresponder al minuto actual o ser futuro.");

                    var scopeValidation = await _campaignSchedulingScopeValidator.ValidateAsync(
                        campaign,
                        "No hay conectores activos para el alcance. Configure al menos una fuente de evidencia antes de programar la recurrencia.",
                        ct
                    );
                    if (scopeValidation.Error is not null)
                    {
                        return scopeValidation.Error;
                    }

                    if (beforeApply is not null && await beforeApply(campaign, ct) is { } proposal) return proposal;

                    using var storedDocument = JsonDocument.Parse(campaign.ScopeJson);
                    var storedPayload = storedDocument.RootElement;

                    ApplyRecurrence(
                        campaign,
                        definition,
                        firstOccurrence,
                        shouldIncrementRevision: true
                    );
                    campaign.ScopeJson = MergeRecurrenceIntoStoredPayload(
                        storedPayload,
                        payload
                    );
                    campaign.Status = CertificationCampaignStatuses.Scheduled;
                    campaign.StartDate = firstOccurrence.OccursAtUtc;
                    campaign.EndDate = null;
                    campaign.UpdatedAt = DateTimeOffset.UtcNow;
                    _db.Update(campaign);
                    _db.Add(new CertificationCampaignEvent
                    {
                        CertificationCampaignId = campaign.Id,
                        Stage = "RecurrenceActivated",
                        Level = "Information",
                        Message = $"Recurrencia activada. Primera ocurrencia: {firstOccurrence.OccursAtUtc:u}.",
                        DetailsJson = JsonSerializer.Serialize(new
                        {
                            actor = _currentSysUser.Username,
                            correlationId = _currentSysUser.CorrelationId,
                            recurrence = RecurrenceSnapshot(campaign)
                        })
                    });
                    await _db.SaveChangesAsync(ct);
                    return UseCaseResponse.Accepted(new
                    {
                        message = "La recurrencia quedó activa. El Worker generará una sola ejecución por ocurrencia, sin duplicados.",
                        campaign = RecurrenceCampaignResponse(campaign)
                    });
                },
                cancellationToken
            );


            return response;
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
        {
            return UseCaseResponse.Conflict("La campaña cambió durante la activación de la recurrencia. Actualizá el listado e intentá nuevamente.");
        }
    }

    internal async Task<UseCaseResponse> ReprogramAsync(
        Guid id,
        JsonElement payload,
        CancellationToken cancellationToken,
        Func<CertificationCampaign, CancellationToken, Task<UseCaseResponse?>>? beforeApply = null
    )
    {
        var recurrenceRequest = await _recurrenceRequestValidator.ReadAsync(
            payload,
            "La fecha y hora de inicio de la nueva recurrencia debe corresponder al minuto actual o ser futura.",
            cancellationToken,
            allowPastStart: true
        );
        if (recurrenceRequest.Error is not null)
        {
            return UseCaseResponse.BadRequest(recurrenceRequest.Error);
        }

        var definition = recurrenceRequest.Definition!;
        var firstOccurrence = recurrenceRequest.FirstOccurrence!;
        var reason = StringProp(
            payload,
            "reason"
        )?.Trim() ?? string.Empty;
        var expectedRowVersion = StringProp(
            payload,
            "rowVersion"
        );
        if (expectedRowVersion is null)
        {
            return UseCaseResponse.BadRequest("Falta la versión de la campaña. Actualizá el listado antes de reprogramar.");
        }

        object? previousValues = null;
        try
        {
            var response = await _db.ExecuteTransactionAsync(
                async ct =>
                {
                    var campaign = await _db.Query<CertificationCampaign>().FirstOrDefaultAsync(
                        x => x.PublicId == id,
                        ct
                    );
                    if (campaign is null)
                    {
                        return UseCaseResponse.NotFound();
                    }

                    var authorizationError = await _campaignAccessService.ValidateManageAccessAsync(
                        campaign,
                        ct
                    );
                    if (authorizationError is not null)
                    {
                        return authorizationError;
                    }

                    if (campaign.Status == CertificationCampaignStatuses.Draft
                        || string.IsNullOrWhiteSpace(campaign.RecurrenceFrequency)
                        || string.Equals(
                            campaign.RecurrenceStatus,
                            CertificationCampaignRecurrenceStatuses.Cancelled,
                            StringComparison.OrdinalIgnoreCase
                        )
                        || string.Equals(
                            campaign.RecurrenceStatus,
                            CertificationCampaignRecurrenceStatuses.Completed,
                            StringComparison.OrdinalIgnoreCase
                        ))
                    {
                        return UseCaseResponse.Conflict("La campaña no tiene una recurrencia vigente para reprogramar.");
                    }

                    if (!MatchesExpectedRowVersion(
                        campaign,
                        expectedRowVersion
                    ))
                    {
                        return UseCaseResponse.Conflict("La campaña fue modificada por otro usuario. Actualizá el listado antes de reprogramar.");
                    }

                    if (await _campaignQueueService.HasRunningRecurringJobAsync(
                        campaign.Id,
                        ct
                    ))
                    {
                        return UseCaseResponse.Conflict("La ocurrencia actual ya fue tomada por el Worker. Esperá su finalización antes de reprogramar las ocurrencias futuras.");
                    }

                    if (campaign.RecurrenceStatus == CertificationCampaignRecurrenceStatuses.Active && SameRecurrence(campaign, definition))
                        return UseCaseResponse.Ok(new { message = "La agenda no tiene cambios.", unchanged = true, campaign = RecurrenceCampaignResponse(campaign) });

                    if (!CertificationSchedulingPolicy.IsCurrentOrFutureUtcMinute(firstOccurrence.OccursAtUtc, DateTimeOffset.UtcNow))
                        return UseCaseResponse.BadRequest("El inicio de la recurrencia debe corresponder al minuto actual o ser futuro.");

                    if (beforeApply is not null && await beforeApply(campaign, ct) is { } proposal) return proposal;

                    previousValues = CampaignEditSnapshot(campaign);
                    var cancelledJobs = await _campaignQueueService.CancelPendingRecurringJobsAsync(
                        campaign.Id,
                        reason,
                        ct
                    );
                    using var storedDocument = JsonDocument.Parse(campaign.ScopeJson);
                    ApplyRecurrence(
                        campaign,
                        definition,
                        firstOccurrence,
                        shouldIncrementRevision: true
                    );
                    campaign.ScopeJson = MergeRecurrenceIntoStoredPayload(
                        storedDocument.RootElement,
                        payload
                    );
                    campaign.Status = CertificationCampaignStatuses.Scheduled;
                    campaign.StartDate = firstOccurrence.OccursAtUtc;
                    campaign.EndDate = null;
                    campaign.UpdatedAt = DateTimeOffset.UtcNow;
                    _db.Update(campaign);
                    _db.Add(new CertificationCampaignEvent
                    {
                        CertificationCampaignId = campaign.Id,
                        Stage = "RecurrenceRescheduled",
                        Level = "Information",
                        Message = $"Recurrencia reprogramada{ReasonSuffix(reason)}",
                        DetailsJson = JsonSerializer.Serialize(new
                        {
                            actor = _currentSysUser.Username,
                            correlationId = _currentSysUser.CorrelationId,
                            reason,
                            cancelledJobs,
                            previous = previousValues,
                            current = RecurrenceSnapshot(campaign)
                        })
                    });
                    await _db.SaveChangesAsync(ct);
                    return UseCaseResponse.Ok(new
                    {
                        message = "La recurrencia fue reprogramada. El cambio aplica sólo a ocurrencias futuras.",
                        campaign = RecurrenceCampaignResponse(campaign),
                        cancelledJobs
                    });
                },
                cancellationToken
            );


            return response;
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
        {
            return UseCaseResponse.Conflict("La campaña cambió durante la reprogramación de la recurrencia. Actualizá el listado e intentá nuevamente.");
        }
    }
}
