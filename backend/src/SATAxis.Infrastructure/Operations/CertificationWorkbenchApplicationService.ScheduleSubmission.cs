using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchCampaignProjector;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchPayloadReader;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchRecurrenceState;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class CertificationWorkbenchApplicationService
{
    public Task<UseCaseResponse> ExecuteManuallyAsync(Guid campaignId, string? operationReason = null, CancellationToken cancellationToken = default)
        => ExecuteCampaignAsync(campaignId, operationReason, null, cancellationToken);

    public Task<UseCaseResponse> RunDraftAsync(Guid campaignId, byte[] rowVersion, string? operationReason, CancellationToken cancellationToken)
        => rowVersion is not { Length: > 0 }
            ? Task.FromResult(UseCaseResponse.BadRequest("Falta la versión del borrador."))
            : ExecuteCampaignAsync(campaignId, operationReason, rowVersion, cancellationToken);

    private async Task<UseCaseResponse> ExecuteCampaignAsync(Guid campaignId, string? operationReason, byte[]? draftVersion,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _db.ExecuteTransactionAsync(async ct =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(GovernanceDb, ct);
                var managed = await _campaignAccessService.LoadManagedCampaignAsync(campaignId, ct);
                if (managed.Error is not null) return managed.Error;
                var campaign = managed.Campaign!;
                if (draftVersion is not null && (campaign.Status != CertificationCampaignStatuses.Draft
                    || !campaign.RowVersion.SequenceEqual(draftVersion)))
                    return UseCaseResponse.Conflict("El borrador cambió. Volvé a abrirlo antes de ejecutar.");
                var blocked = await _campaignQueueService.ValidateCampaignMutationAsync(campaign.Id, ct);
                if (blocked is not null) return blocked;
                var requirements = await OperationReasonPolicyResolver.ResolveAsync(GovernanceDb,
                    [new(nameof(CertificationCampaign), ExecutionOperationTypes.RunManually)], false, ct);
                string? reason;
                try { reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode); }
                catch (System.ComponentModel.DataAnnotations.ValidationException exception) { return UseCaseResponse.BadRequest(exception.Message); }
                var body = JsonSerializer.SerializeToElement(new { rowVersion = Convert.ToBase64String(campaign.RowVersion), reason });
                if (campaign.Status != CertificationCampaignStatuses.Draft)
                {
                    var additional = await ExecuteAdditionalRunAsync(campaign, body, _campaignQueueService,
                        new CertificationWorkbenchCampaignSchedulingScopeValidator(_scopeBuilder, _campaignOwnerService),
                        (entity, token) => PrepareScheduleGovernanceAsync(entity, body, "CertificationCampaignManualExecution", token), ct);
                    if ((int)additional.Status < 400 && additional.Value is not null)
                    {
                        var outcome = JsonSerializer.SerializeToElement(additional.Value);
                        if (outcome.TryGetProperty("job", out var job) && job.ValueKind == JsonValueKind.Object)
                            await _audit.WriteCapturedOperationReasonAsync("CertificationCampaignManualExecution",
                                nameof(CertificationCampaign), campaign.PublicId, newValues: additional.Value,
                                justification: reason ?? string.Empty,
                                required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct);
                    }
                    return additional;
                }
                var response = await ActivateRunDraftAsync(campaign, body, _campaignQueueService,
                    new CertificationWorkbenchCampaignSchedulingScopeValidator(_scopeBuilder, _campaignOwnerService),
                    (entity, token) => PrepareScheduleGovernanceAsync(entity, body, "CertificationCampaignStarted", token), ct);
                if ((int)response.Status >= 400) throw new ScheduleCommandRejectedException(response);
                if (campaign.Status != CertificationCampaignStatuses.Draft)
                    await _audit.WriteCapturedOperationReasonAsync("CertificationCampaignStarted", nameof(CertificationCampaign), campaign.PublicId,
                        newValues: CampaignEditSnapshot(campaign), justification: reason ?? string.Empty,
                        required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct);
                return response;
            }, cancellationToken, IsolationLevel.Serializable);
        }
        catch (ScheduleCommandRejectedException error) { return error.Response; }
        catch (DbUpdateConcurrencyException) { return UseCaseResponse.Conflict("La Campaña cambió durante su activación. Recargue los datos antes de continuar."); }
    }

    private async Task<UseCaseResponse> CreateAndActivateCampaignAsync(JsonElement payload, bool runNow, CancellationToken cancellationToken)
    {
        try
        {
            return await _db.ExecuteTransactionAsync(async ct =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(GovernanceDb, ct);
                var preparation = await _campaignSubmissionService.PrepareAsync(payload,
                    "No hay conectores activos para el alcance. Configure al menos una fuente de evidencia antes de activar la Campaña.", ct);
                if (preparation.Error is not null) throw new ScheduleCommandRejectedException(preparation.Error);
                var requirements = await OperationReasonPolicyResolver.ResolveAsync(GovernanceDb,
                    [new(nameof(CertificationCampaign), runNow ? ExecutionOperationTypes.RunManually : ExecutionOperationTypes.Schedule)], false, ct);
                string? reason;
                try { reason = OperationReasonRules.NormalizeAndValidate(StringProp(payload, "reason"), requirements.EffectiveMode); }
                catch (System.ComponentModel.DataAnnotations.ValidationException exception) { return UseCaseResponse.BadRequest(exception.Message); }
                var mode = runNow ? CertificationWorkbenchCampaignMode.RunNow : IsRecurringPayload(payload)
                    ? CertificationWorkbenchCampaignMode.Recurring : CertificationWorkbenchCampaignMode.ScheduleOnce;
                CertificationCampaign? source = null;
                if (payload.TryGetProperty("sourceCampaignId", out var sourceId))
                {
                    if (sourceId.ValueKind != JsonValueKind.String || !sourceId.TryGetGuid(out var id) || id == Guid.Empty)
                        return UseCaseResponse.BadRequest("La campaña de origen no es válida.");
                    var managed = await _campaignAccessService.LoadManagedCampaignAsync(id, ct);
                    if (managed.Error is not null) return managed.Error;
                    source = managed.Campaign!;
                    if (StringProp(payload, "rowVersion") != Convert.ToBase64String(source.RowVersion))
                        return UseCaseResponse.Conflict("La campaña de origen cambió. Volvé a abrirla antes de crear una nueva versión.");
                }
                var creation = await _campaignSubmissionService.CreateAsync(payload, preparation.Scope!, mode, preparation.Ownership!, source, ct, inert: true);
                if (creation.Error is not null) throw new ScheduleCommandRejectedException(creation.Error);
                var campaign = creation.Campaign!;
                var action = runNow ? "CertificationCampaignStarted" : IsRecurringPayload(payload)
                    ? "CertificationCampaignRecurrenceActivated" : "CertificationCampaignScheduled";
                if (!creation.Created)
                {
                    var originalTaskId = await ExecutionQueueDependencyQuery.ReadCommitted(GovernanceDb).AsNoTracking()
                        .Where(x => !x.IsDeleted && x.EntityType == nameof(CertificationCampaign) && x.EntityId == campaign.Id
                            && x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
                            && (x.OperationType == ExecutionOperationTypes.RunManually || x.OperationType == ExecutionOperationTypes.Schedule)
                            && x.PayloadJson.Contains(action)).OrderBy(x => x.Id).Select(x => (Guid?)x.PublicId).FirstOrDefaultAsync(ct);
                    var existingTask = originalTaskId.HasValue
                        ? await (_tasks ?? new AccessChangeTaskApplicationService(GovernanceDb, _currentSysUser)).GetByIdAsync(originalTaskId.Value, ct) : null;
                    return UseCaseResponse.Accepted(new { message = "La solicitud ya había sido procesada. Se conserva la Campaña y su operación original sin duplicados.",
                        campaign = CertificationWorkbenchRecurrenceProjector.RecurrenceCampaignResponse(campaign), governedTask = existingTask, job = (object?)null });
                }
                await _audit.WriteCapturedOperationReasonAsync(source is null ? "CreateCampaignDraft" : "CertificationCampaignCloned",
                    nameof(CertificationCampaign), campaign.PublicId, oldValues: source is null ? null : CampaignEditSnapshot(source),
                    newValues: CampaignEditSnapshot(campaign), justification: reason ?? string.Empty,
                    required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct,
                    message: "Se creó una definición inerte antes de solicitar su activación.");
                var request = JsonSerializer.SerializeToNode(new CertificationCampaignInitialScheduleRequest { RowVersion = campaign.RowVersion }, DraftUpdateJson)!.AsObject();
                foreach (var key in request.Select(x => x.Key).Where(x => x != "rowVersion").ToArray())
                    if (payload.TryGetProperty(key, out var value)) request[key] = JsonNode.Parse(value.GetRawText());
                var body = JsonSerializer.SerializeToElement(request, DraftUpdateJson);
                var response = runNow
                    ? await ActivateRunDraftAsync(campaign, body, _campaignQueueService,
                        new CertificationWorkbenchCampaignSchedulingScopeValidator(_scopeBuilder, _campaignOwnerService),
                        (entity, token) => PrepareScheduleGovernanceAsync(entity, body, action, token), ct)
                    : await ScheduleDraftCoreAsync(campaign.PublicId, body, ct, newlyCreatedCampaign: campaign);
                if ((int)response.Status >= 400) throw new ScheduleCommandRejectedException(response);
                if (runNow && campaign.Status != CertificationCampaignStatuses.Draft)
                    await _audit.WriteCapturedOperationReasonAsync(action, nameof(CertificationCampaign), campaign.PublicId,
                        newValues: CampaignEditSnapshot(campaign), justification: reason ?? string.Empty,
                        required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct);
                return response;
            }, cancellationToken, IsolationLevel.Serializable);
        }
        catch (ScheduleCommandRejectedException error) { return error.Response; }
        catch (DbUpdateConcurrencyException) { return UseCaseResponse.Conflict("La Campaña cambió durante la solicitud. Recargue los datos antes de continuar."); }
    }

    private async Task<UseCaseResponse> ActivateRunDraftAsync(CertificationCampaign campaign, JsonElement body,
        CertificationWorkbenchCampaignQueueService queue, CertificationWorkbenchCampaignSchedulingScopeValidator scopeValidator,
        Func<CertificationCampaign, CancellationToken, Task<UseCaseResponse?>>? beforeApply, CancellationToken ct)
    {
        if (campaign.Status != CertificationCampaignStatuses.Draft)
            return UseCaseResponse.Conflict("Sólo se puede iniciar una Campaña desde su borrador.");
        if (StringProp(body, "rowVersion") != Convert.ToBase64String(campaign.RowVersion))
            return UseCaseResponse.Conflict("La Campaña cambió después de solicitar su activación.");
        if (await queue.IsPausedAsync(ct)) return UseCaseResponse.Conflict("El servicio de procesos batch está pausado. Reactívelo antes de ejecutar la Campaña.");
        if ((await queue.LoadPendingExecutionJobsAsync(campaign.Id, ct)).Count > 0 || await queue.HasRunningExecutionJobAsync(campaign.Id, ct))
            return UseCaseResponse.Conflict("La Campaña ya tiene una ejecución pendiente o en curso.");
        var validation = await scopeValidator.ValidateAsync(campaign,
            "No hay conectores activos para el alcance aprobado de la Campaña.", ct);
        if (validation.Error is not null) return validation.Error;
        if (beforeApply is not null && await beforeApply(campaign, ct) is { } proposal) return proposal;
        campaign.Status = CertificationCampaignStatuses.Scheduled;
        campaign.Schedule = "RunNow"; campaign.StartDate = DateTimeOffset.UtcNow; campaign.UpdatedAt = DateTimeOffset.UtcNow;
        _db.Update(campaign);
        _db.Add(new CertificationCampaignEvent { CertificationCampaignId = campaign.Id, Stage = "Queued", Level = "Information",
            Message = "Campaña activada y enviada a SATAxis Worker tras satisfacer su gobierno.",
            DetailsJson = JsonSerializer.Serialize(new { actor = _currentSysUser.Username, correlationId = _currentSysUser.CorrelationId }) });
        await _db.SaveChangesAsync(ct);
        var job = await queue.EnqueueAsync(campaign, validation.Scope!, campaign.StartDate.Value, "CertificationWorkbench", ct);
        return UseCaseResponse.Accepted(new { message = "La Campaña fue activada y enviada a SATAxis Worker.",
            campaign = RunCampaignResponse(campaign), job = new { id = job.PublicId, job.Status, job.AvailableAt }, queueItem = job,
            scope = CampaignScopeResponse(validation.Scope!) });
    }
}
