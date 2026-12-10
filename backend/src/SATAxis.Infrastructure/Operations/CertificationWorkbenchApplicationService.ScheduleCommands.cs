using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchCampaignProjector;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchPayloadReader;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchRecurrenceState;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class CertificationWorkbenchApplicationService
{
    public Task<UseCaseResponse> ScheduleDraftAsync(Guid id, JsonElement payload, CancellationToken ct)
        => ScheduleDraftCoreAsync(id, payload, ct);

    private Task<UseCaseResponse> ScheduleDraftCoreAsync(Guid id, JsonElement payload, CancellationToken ct,
        CertificationCampaign? newlyCreatedCampaign = null)
        => ExecuteScheduleCommandAsync<CertificationCampaignInitialScheduleRequest>(id, payload,
            "CertificationCampaignScheduled",
            (campaign, body, gate, token) => IsRecurringPayload(body) ? _recurrenceSchedulingService.ScheduleDraftAsync(campaign, body, token, gate)
                : _oneTimeSchedulingService.ScheduleDraftAsync(campaign, body, token, gate),
            ct, scheduling: true, newlyCreatedCampaign: newlyCreatedCampaign);

    public Task<UseCaseResponse> ReprogramScheduledAsync(Guid id, JsonElement payload, CancellationToken ct)
        => ExecuteScheduleCommandAsync<PutCertificationCampaignScheduleRequest>(id, payload,
            "CertificationCampaignRescheduled",
            (_, body, gate, token) => IsRecurringPayload(body) ? _recurrenceSchedulingService.ReprogramAsync(id, body, token, gate)
                : _oneTimeSchedulingService.ReprogramAsync(id, body, token, gate), ct, scheduling: true, requireSameMode: true);

    public Task<UseCaseResponse> CancelScheduledAsync(Guid id, JsonElement payload, CancellationToken ct)
        => ExecuteScheduleCommandAsync<CertificationCampaignCancelRequest>(id, payload, "CertificationCampaignCancelled",
            (_, body, gate, token) => _oneTimeSchedulingService.CancelAsync(id, body, token, gate), ct, recurrenceOnly: false);

    public Task<UseCaseResponse> PauseRecurrenceAsync(Guid id, JsonElement payload, CancellationToken ct)
        => ExecuteScheduleCommandAsync<CertificationCampaignRecurrenceControlRequest>(id, payload, "CertificationCampaignRecurrencePaused",
            (_, body, gate, token) => _recurrenceControlService.PauseAsync(id, body, token, gate), ct, recurrenceOnly: true);

    public Task<UseCaseResponse> ResumeRecurrenceAsync(Guid id, JsonElement payload, CancellationToken ct)
        => ExecuteScheduleCommandAsync<CertificationCampaignRecurrenceControlRequest>(id, payload, "CertificationCampaignRecurrenceResumed",
            (_, body, gate, token) => _recurrenceControlService.ResumeAsync(id, body, token,
                async (entity, applyToken) => await ValidateRecurrenceResumptionAsync(entity, applyToken)
                    ?? await gate(entity, applyToken)), ct, recurrenceOnly: true);

    public Task<UseCaseResponse> CancelRecurrenceAsync(Guid id, JsonElement payload, CancellationToken ct)
        => ExecuteScheduleCommandAsync<CertificationCampaignRecurrenceControlRequest>(id, payload, "CertificationCampaignRecurrenceCancelled",
            (_, body, gate, token) => _recurrenceControlService.CancelAsync(id, body, token, gate), ct, recurrenceOnly: true);

    private async Task<UseCaseResponse> ExecuteScheduleCommandAsync<TRequest>(Guid id, JsonElement payload, string action,
        Func<CertificationCampaign, JsonElement, Func<CertificationCampaign, CancellationToken, Task<UseCaseResponse?>>, CancellationToken, Task<UseCaseResponse>> execute,
        CancellationToken ct, bool scheduling = false, bool requireSameMode = false, bool? recurrenceOnly = null,
        CertificationCampaign? newlyCreatedCampaign = null) where TRequest : PutRequest
    {
        TRequest request;
        JsonElement body;
        try
        {
            UpdateJsonMembers.RejectDuplicates(payload, StringComparer.OrdinalIgnoreCase);
            request = payload.Deserialize<TRequest>(DraftUpdateJson) ?? throw new JsonException();
            Validator.ValidateObject(request, new ValidationContext(request), validateAllProperties: true);
            body = JsonSerializer.SerializeToElement(request, DraftUpdateJson);
            if (scheduling)
            {
                var recurring = IsRecurringPayload(body);
                if ((recurring && StringProp(body, "startAt") is not null)
                    || (!recurring && body.EnumerateObject().Any(x => x.Name.StartsWith("recurrence", StringComparison.OrdinalIgnoreCase)
                        && x.Value.ValueKind != JsonValueKind.Null)))
                    return UseCaseResponse.BadRequest("La agenda debe ser puntual o recurrente; no se pueden mezclar sus campos.");
                if (recurring) action = requireSameMode ? "CertificationCampaignRecurrenceRescheduled" : "CertificationCampaignRecurrenceActivated";
            }
        }
        catch (JsonException) { return UseCaseResponse.BadRequest("El comando de agenda contiene propiedades o valores no admitidos."); }
        catch (ValidationException) { return UseCaseResponse.BadRequest("Indique una versión válida y los datos requeridos del comando de agenda."); }

        // La transacción exterior incluye los servicios internos, la cola, el evento y la auditoría.
        // Una respuesta fallida también debe hacer rollback: un servicio interno puede detectar
        // concurrencia después de haber guardado parte del agregado.
        try
        {
            return await _db.ExecuteTransactionAsync(async token =>
            {
                await SATAxis.Infrastructure.Persistence.ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(GovernanceDb, token);
                var campaign = newlyCreatedCampaign;
                if (campaign is null)
                {
                    var managed = await _campaignAccessService.LoadManagedCampaignAsync(id, token);
                    if (managed.Error is not null) return managed.Error;
                    campaign = managed.Campaign!;
                }
                var blocked = await _campaignQueueService.ValidateCampaignMutationAsync(campaign.Id, token);
                if (blocked is not null) return blocked;
                var recurring = !string.IsNullOrWhiteSpace(campaign.RecurrenceFrequency);
                if ((requireSameMode && recurring != IsRecurringPayload(body))
                    || (recurrenceOnly.HasValue && recurrenceOnly.Value != recurring))
                    return UseCaseResponse.Conflict("El comando no corresponde al tipo de agenda de la campaña. Recargue la campaña.");

                var reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(GovernanceDb,
                    ScheduleOperations(campaign, action, body)
                        .Select(operation => new ModelChangePolicyScope(nameof(CertificationCampaign), operation)).ToArray(),
                    false, token);
                string? operationReason;
                try { operationReason = OperationReasonRules.NormalizeAndValidate(StringProp(body, "reason"), reasonRequirements.EffectiveMode); }
                catch (ValidationException exception) { return UseCaseResponse.BadRequest(exception.Message); }

                var beforeVersion = campaign.RowVersion.ToArray();
                var noticeOperations = ScheduleOperations(campaign, action, body);
                var noticeBefore = await CatalogResponsibilityNotice.ReadAsync(GovernanceDb, campaign, token);
                var before = CampaignEditSnapshot(campaign);
                var beforeState = ScheduleState(campaign);
                var response = await execute(campaign, body,
                    (entity, applyToken) => PrepareScheduleGovernanceAsync(entity, body, action, applyToken), token);
                if ((int)response.Status >= 400) throw new ScheduleCommandRejectedException(response);
                if (!beforeVersion.SequenceEqual(campaign.RowVersion))
                {
                    var afterState = ScheduleState(campaign);
                    var requested = payload.EnumerateObject().Select(x => JsonNamingPolicy.CamelCase.ConvertName(x.Name))
                        .Where(x => x is not "rowVersion" and not "reason" and not "operationReason").OrderBy(x => x, StringComparer.Ordinal).ToArray();
                    var changed = afterState.Where(x => !JsonNode.DeepEquals(beforeState[x.Key], x.Value))
                        .Select(x => x.Key).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                    await _audit.WriteCapturedChangeAsync(action, nameof(CertificationCampaign), campaign.PublicId,
                        before, CampaignEditSnapshot(campaign),
                        new { baseRowVersion = Convert.ToBase64String(beforeVersion), requestedProperties = requested, changedProperties = changed },
                        justification: operationReason ?? string.Empty,
                        required: reasonRequirements.EffectiveMode == OperationReasonMode.Required,
                        cancellationToken: token);
                    if (!noticeOperations.Contains(ExecutionOperationTypes.RunManually))
                        await CatalogResponsibilityNotice.CaptureAppliedAsync(GovernanceDb, campaign, noticeOperations, token, before: noticeBefore);
                }
                return response;
            }, ct, IsolationLevel.Serializable);
        }
        catch (ScheduleCommandRejectedException exception) { return exception.Response; }
        catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
        { return UseCaseResponse.Conflict("La campaña o su trabajo cambió durante la operación. Recargue antes de continuar."); }
    }

    private static JsonObject ScheduleState(CertificationCampaign campaign) => JsonSerializer.SerializeToNode(new
    {
        startAt = campaign.StartDate, campaign.Status, campaign.EndDate, campaign.Schedule,
        campaign.RecurrenceFrequency, campaign.RecurrenceWeekDay, campaign.RecurrenceDayMode, campaign.RecurrenceDayOfMonth,
        campaign.RecurrenceWeekOrdinal, campaign.RecurrenceMonthInterval, campaign.RecurrenceMonth, campaign.RecurrenceStartLocal,
        campaign.RecurrenceEndLocalDate, campaign.RecurrenceMaxOccurrences, campaign.RecurrenceStatus, campaign.RecurrenceRevision,
        campaign.NextOccurrenceAt, campaign.RecurrenceGeneratedOccurrences
    }, DraftUpdateJson)!.AsObject();

    private sealed class ScheduleCommandRejectedException(UseCaseResponse response) : Exception("El comando de agenda fue rechazado.")
    {
        public UseCaseResponse Response { get; } = response;
    }
}
