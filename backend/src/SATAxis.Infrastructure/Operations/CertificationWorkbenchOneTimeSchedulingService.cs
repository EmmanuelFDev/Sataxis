using System.Text.Json;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Querying;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchCampaignControlReader;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchCampaignProjector;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchPayloadReader;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchOneTimeSchedulingService
{
    private readonly IApplicationDataSession _db;
    private readonly ISystemTimeZoneProvider _systemTimeZone;
    private readonly ICurrentSysUserService _currentSysUser;
    private readonly CertificationWorkbenchCampaignAccessService _campaignAccessService;
    private readonly CertificationWorkbenchCampaignQueueService _campaignQueueService;
    private readonly CertificationWorkbenchCampaignSchedulingScopeValidator _campaignSchedulingScopeValidator;

    internal CertificationWorkbenchOneTimeSchedulingService(
        IApplicationDataSession db,
        ISystemTimeZoneProvider systemTimeZone,
        ICurrentSysUserService currentSysUser,
        CertificationWorkbenchCampaignAccessService campaignAccessService,
        CertificationWorkbenchCampaignQueueService campaignQueueService,
        CertificationWorkbenchCampaignSchedulingScopeValidator campaignSchedulingScopeValidator
    )
    {
        _db = db;
        _systemTimeZone = systemTimeZone;
        _currentSysUser = currentSysUser;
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
        var systemTimeZone = await _systemTimeZone.GetAsync(cancellationToken);
        var startAt = DateProp(
            payload,
            "startAt",
            systemTimeZone
        );
        var expectedRowVersion = StringProp(
            payload,
            "rowVersion"
        );
        if (!startAt.HasValue)
        {
            return UseCaseResponse.BadRequest("La fecha programada debe corresponder al minuto actual o ser futura.");
        }

        if (expectedRowVersion is null)
        {
            return UseCaseResponse.BadRequest("Falta la versión del borrador. Actualizá el listado antes de programar.");
        }
        object? previousValues = null;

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

                    var pendingJobs = await _campaignQueueService.LoadPendingExecutionJobsAsync(
                        campaign.Id,
                        ct
                    );
                    if (string.Equals(
                        campaign.Status,
                        CertificationCampaignStatuses.Scheduled,
                        StringComparison.OrdinalIgnoreCase
                    ))
                    {
                        if (campaign.StartDate == startAt && pendingJobs.Count == 1)
                        {
                            var existingQueueItem = pendingJobs[0];
                            return UseCaseResponse.Accepted(new
                            {
                                message = "La solicitud ya había sido procesada. Se devolvieron la campaña y el trabajo existentes sin crear un duplicado.",
                                campaign = new
                                {
                                    id = campaign.PublicId,
                                    campaign.Code,
                                    campaign.Status,
                                    campaign.StartDate,
                                    rowVersion = Convert.ToBase64String(campaign.RowVersion)
                                },
                                job = new
                                {
                                    id = existingQueueItem.PublicId,
                                    existingQueueItem.Status,
                                    existingQueueItem.AvailableAt
                                }
                            });
                        }

                        return UseCaseResponse.Conflict("La campaña ya está Programada. Usá Reprogramar para cambiar sus fechas.");
                    }

                    if (!string.Equals(
                        campaign.Status,
                        CertificationCampaignStatuses.Draft,
                        StringComparison.OrdinalIgnoreCase
                    ))
                    {
                        return UseCaseResponse.Conflict("Sólo se pueden programar campañas en estado Borrador.");
                    }

                    if (!MatchesExpectedRowVersion(
                        campaign,
                        expectedRowVersion
                    ))
                    {
                        return UseCaseResponse.Conflict("La campaña fue modificada por otro usuario. Actualizá el listado antes de programar.");
                    }

                    if (pendingJobs.Count != 0)
                    {
                        return UseCaseResponse.Conflict("El borrador ya tiene un trabajo pendiente asociado. Revisá el Monitor de procesos antes de programar.");
                    }

                    if (!CertificationSchedulingPolicy.IsCurrentOrFutureUtcMinute(startAt.Value, DateTimeOffset.UtcNow))
                        return UseCaseResponse.BadRequest("La fecha programada debe corresponder al minuto actual o ser futura.");

                    var scopeValidation = await _campaignSchedulingScopeValidator.ValidateAsync(
                        campaign,
                        "No hay conectores activos para el alcance. Configure al menos una fuente de evidencia antes de programar la campaña.",
                        ct
                    );
                    if (scopeValidation.Error is not null)
                    {
                        return scopeValidation.Error;
                    }

                    if (beforeApply is not null && await beforeApply(campaign, ct) is { } proposal) return proposal;

                    var scope = scopeValidation.Scope!;
                    var now = DateTimeOffset.UtcNow;
                    previousValues = CampaignEditSnapshot(campaign);
                    campaign.Status = CertificationCampaignStatuses.Scheduled;
                    campaign.StartDate = startAt;
                    campaign.Schedule = "Once";
                    campaign.UpdatedAt = now;
                    _db.Update(campaign);
                    _db.Add(new CertificationCampaignEvent
                    {
                        CertificationCampaignId = campaign.Id,
                        Stage = "Scheduled",
                        Level = "Information",
                        Message = $"Borrador programado para {startAt.Value:u} y enviado a SATAxis Worker.",
                        DetailsJson = JsonSerializer.Serialize(new
                        {
                            actor = _currentSysUser.Username,
                            correlationId = _currentSysUser.CorrelationId,
                            previous = previousValues,
                            current = CampaignEditSnapshot(campaign)
                        })
                    });
                    await _db.SaveChangesAsync(ct);
                    var queueItem = await _campaignQueueService.EnqueueAsync(
                        campaign,
                        scope,
                        startAt.Value,
                        "CertificationWorkbenchDraftSchedule",
                        ct
                    );

                    return UseCaseResponse.Accepted(new
                    {
                        message = "El borrador quedó programado y se creó un único trabajo para SATAxis Worker.",
                        campaign = new
                        {
                            id = campaign.PublicId,
                            campaign.Code,
                            campaign.Status,
                            campaign.StartDate,
                            rowVersion = Convert.ToBase64String(campaign.RowVersion)
                        },
                        job = new
                        {
                            id = queueItem.PublicId,
                            queueItem.Status,
                            queueItem.AvailableAt
                        },
                        scope = new
                        {
                            scope.Name,
                            persons = scope.Persons.Count,
                            accounts = scope.Accounts.Count,
                            connectors = scope.Connectors.Count
                        }
                    });
                },
                cancellationToken
            );


            return response;
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
        {
            return UseCaseResponse.Conflict("La campaña cambió durante la programación. Actualizá el listado e intentá nuevamente.");
        }
    }

    internal async Task<UseCaseResponse> ReprogramAsync(
        Guid id,
        JsonElement payload,
        CancellationToken cancellationToken,
        Func<CertificationCampaign, CancellationToken, Task<UseCaseResponse?>>? beforeApply = null
    )
    {
        var systemTimeZone = await _systemTimeZone.GetAsync(cancellationToken);
        var startAt = DateProp(
            payload,
            "startAt",
            systemTimeZone
        );
        var reason = StringProp(
            payload,
            "reason"
        )?.Trim();
        var expectedRowVersion = StringProp(
            payload,
            "rowVersion"
        );
        if (!startAt.HasValue)
        {
            return UseCaseResponse.BadRequest("La nueva fecha programada debe corresponder al minuto actual o ser futura.");
        }

        if (expectedRowVersion is null)
        {
            return UseCaseResponse.BadRequest("Falta la versión de la campaña. Actualizá el listado antes de reprogramar.");
        }

        try
        {
            return await _db.ExecuteTransactionAsync(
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

                    if (!string.Equals(
                        campaign.Status,
                        CertificationCampaignStatuses.Scheduled,
                        StringComparison.OrdinalIgnoreCase
                    ))
                    {
                        return UseCaseResponse.Conflict("Sólo se pueden reprogramar campañas en estado Programada.");
                    }

                    if (!MatchesExpectedRowVersion(
                        campaign,
                        expectedRowVersion
                    ))
                    {
                        return UseCaseResponse.Conflict("La campaña fue modificada por otro usuario. Actualizá el listado antes de reprogramar.");
                    }

                    var pendingJobs = await _campaignQueueService.LoadPendingExecutionJobsAsync(
                        campaign.Id,
                        ct
                    );
                    var running = await _campaignQueueService.HasRunningExecutionJobAsync(
                        campaign.Id,
                        ct
                    );
                    if (running)
                    {
                        return UseCaseResponse.Conflict("La campaña ya fue tomada por el Worker y no puede reprogramarse.");
                    }

                    if (pendingJobs.Count != 1)
                    {
                        return UseCaseResponse.Conflict("No se encontró un único trabajo pendiente para la campaña. Revisá el Monitor de procesos antes de reprogramar.");
                    }

                    var previousValues = CampaignEditSnapshot(campaign);
                    if (campaign.StartDate == startAt && pendingJobs[0].AvailableAt == startAt)
                    {
                        return UseCaseResponse.Ok(new { message = "La agenda no tiene cambios.", unchanged = true,
                            campaign = new { id = campaign.PublicId, rowVersion = Convert.ToBase64String(campaign.RowVersion) } });
                    }
                    if (!CertificationSchedulingPolicy.IsCurrentOrFutureUtcMinute(startAt.Value, DateTimeOffset.UtcNow))
                        return UseCaseResponse.BadRequest("La fecha programada debe corresponder al minuto actual o ser futura.");

                    if (beforeApply is not null && await beforeApply(campaign, ct) is { } proposal) return proposal;

                    var previousStartDate = campaign.StartDate;
                    var now = DateTimeOffset.UtcNow;
                    var queueItem = pendingJobs[0];
                    campaign.StartDate = startAt;
                    campaign.Schedule = "Once";
                    campaign.UpdatedAt = now;
                    queueItem.AvailableAt = startAt.Value;
                    queueItem.ProgressMessage = "Campaña reprogramada.";
                    queueItem.UpdatedAt = now;
                    _db.Update(campaign);
                    _db.Update(queueItem);
                    _db.Add(new CertificationCampaignEvent
                    {
                        CertificationCampaignId = campaign.Id,
                        Stage = "Rescheduled",
                        Level = "Information",
                        Message = $"Campaña reprogramada de {previousStartDate:u} a {startAt.Value:u}{ReasonSuffix(reason)}",
                        DetailsJson = JsonSerializer.Serialize(new
                        {
                            actor = _currentSysUser.Username,
                            correlationId = _currentSysUser.CorrelationId,
                            reason,
                            previous = previousValues,
                            current = CampaignEditSnapshot(campaign)
                        })
                    });
                    await _db.SaveChangesAsync(ct);
                    return UseCaseResponse.Ok(new
                    {
                        message = "La campaña y su trabajo pendiente fueron reprogramados en una única operación.",
                        campaign = new
                        {
                            id = campaign.PublicId,
                            campaign.Code,
                            campaign.Status,
                            campaign.StartDate,
                            rowVersion = Convert.ToBase64String(campaign.RowVersion)
                        },
                        queueItem = new
                        {
                            id = queueItem.PublicId,
                            queueItem.Status,
                            queueItem.AvailableAt
                        }
                    });
                },
                cancellationToken
            );
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
        {
            return UseCaseResponse.Conflict("La campaña o su trabajo pendiente cambiaron durante la reprogramación. Actualizá el listado e intentá nuevamente.");
        }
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

        try
        {
            return await _db.ExecuteTransactionAsync(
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
                        campaign.Status,
                        CertificationCampaignStatuses.Scheduled,
                        StringComparison.OrdinalIgnoreCase
                    ))
                    {
                        return UseCaseResponse.Conflict("Sólo se pueden cancelar por este medio campañas en estado Programada.");
                    }

                    if (!MatchesExpectedRowVersion(
                        campaign,
                        expectedRowVersion
                    ))
                    {
                        return UseCaseResponse.Conflict("La campaña fue modificada por otro usuario. Actualizá el listado antes de cancelar.");
                    }

                    var pendingJobs = await _campaignQueueService.LoadPendingExecutionJobsAsync(
                        campaign.Id,
                        ct
                    );
                    var running = await _campaignQueueService.HasRunningExecutionJobAsync(
                        campaign.Id,
                        ct
                    );
                    if (running)
                    {
                        return UseCaseResponse.Conflict("La campaña ya fue tomada por el Worker y no puede cancelarse como trabajo programado.");
                    }

                    if (pendingJobs.Count != 1)
                    {
                        return UseCaseResponse.Conflict("No se encontró un único trabajo pendiente para la campaña. Revisá el Monitor de procesos antes de cancelar.");
                    }

                    if (beforeApply is not null && await beforeApply(campaign, ct) is { } proposal) return proposal;

                    var previousValues = CampaignEditSnapshot(campaign);
                    var now = DateTimeOffset.UtcNow;
                    var queueItem = pendingJobs[0];
                    campaign.Status = CertificationCampaignStatuses.Cancelled;
                    campaign.EndDate = now;
                    campaign.UpdatedAt = now;
                    queueItem.Status = ExecutionQueueStatuses.Cancelled;
                    queueItem.CancelRequested = true;
                    queueItem.CancelRequestedAt = now;
                    queueItem.CancelReason = reason;
                    queueItem.FinishedAt = now;
                    queueItem.ProgressMessage = "Trabajo programado cancelado antes de ser tomado por el Worker.";
                    queueItem.UpdatedAt = now;
                    CertificationWorkbenchCampaignQueueService.RecordAgendaCancellation(queueItem);
                    _db.Update(campaign);
                    _db.Update(queueItem);
                    _db.Add(new CertificationCampaignEvent
                    {
                        CertificationCampaignId = campaign.Id,
                        Stage = "Cancelled",
                        Level = "Information",
                        Message = $"Campaña y trabajo programado cancelados{ReasonSuffix(reason)}",
                        DetailsJson = JsonSerializer.Serialize(new
                        {
                            actor = _currentSysUser.Username,
                            correlationId = _currentSysUser.CorrelationId,
                            reason,
                            previous = previousValues,
                            current = CampaignEditSnapshot(campaign)
                        })
                    });
                    await _db.SaveChangesAsync(ct);
                    return UseCaseResponse.Ok(new
                    {
                        message = "La campaña y su trabajo pendiente fueron cancelados en una única operación.",
                        campaign = new
                        {
                            id = campaign.PublicId,
                            campaign.Code,
                            campaign.Status,
                            campaign.EndDate,
                            rowVersion = Convert.ToBase64String(campaign.RowVersion)
                        },
                        queueItem = new
                        {
                            id = queueItem.PublicId,
                            queueItem.Status,
                            queueItem.CancelRequestedAt
                        }
                    });
                },
                cancellationToken
            );
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
        {
            return UseCaseResponse.Conflict("La campaña o su trabajo pendiente cambiaron durante la cancelación. Actualizá el listado e intentá nuevamente.");
        }
    }
}
