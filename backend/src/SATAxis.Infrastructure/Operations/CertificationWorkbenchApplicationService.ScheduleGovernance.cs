using SATAxis.Application.Auth;
using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchCampaignProjector;
using static SATAxis.Infrastructure.Operations.CertificationWorkbenchPayloadReader;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class CertificationWorkbenchApplicationService
{
    private SataxisDbContext GovernanceDb => (_db as EfApplicationDataSession)?.Context
        ?? throw new InvalidOperationException("No está disponible la persistencia de gobierno de Campañas.");

    private static IReadOnlyList<string> ScheduleOperations(CertificationCampaign campaign, string action, JsonElement body) => action switch
    {
        "CertificationCampaignStarted" or "CertificationCampaignManualExecution" => [ExecutionOperationTypes.RunManually],
        "CertificationCampaignScheduled" or "CertificationCampaignRecurrenceActivated" => [ExecutionOperationTypes.Schedule],
        "CertificationCampaignRecurrenceResumed" => [ExecutionOperationTypes.ResumeSchedule],
        "CertificationCampaignRescheduled" => [ExecutionOperationTypes.Schedule],
        "CertificationCampaignRecurrenceRescheduled" when campaign.RecurrenceStatus == CertificationCampaignRecurrenceStatuses.Paused
            => CertificationWorkbenchRecurrenceState.SameRecurrence(campaign, CertificationWorkbenchRecurrenceDefinitionReader.Read(body).Definition!)
                ? [ExecutionOperationTypes.ResumeSchedule] : [ExecutionOperationTypes.Schedule, ExecutionOperationTypes.ResumeSchedule],
        "CertificationCampaignRecurrenceRescheduled" => [ExecutionOperationTypes.Schedule],
        "CertificationCampaignRecurrencePaused" => [ExecutionOperationTypes.PauseSchedule],
        "CertificationCampaignCancelled" or "CertificationCampaignRecurrenceCancelled" => [ExecutionOperationTypes.CancelSchedule],
        _ => throw new InvalidOperationException("La intención de agenda no está reconocida.")
    };

    private async Task<UseCaseResponse?> PrepareScheduleGovernanceAsync(CertificationCampaign campaign, JsonElement body,
        string action, CancellationToken ct)
    {
        var operations = ScheduleOperations(campaign, action, body);
        IReadOnlyList<string>? requiredPermissions;
        if (action == "CertificationCampaignManualExecution")
        {
            requiredPermissions = [CertificationCampaignRunPermissions.Read, CertificationCampaignRunPermissions.ExecuteAgain];
            if (_permissions is not null) await _permissions.RequireAsync(requiredPermissions, ct);
            else requiredPermissions = null;
        }
        else
            requiredPermissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(CertificationCampaign),
                operations.Where(operation => operation != ExecutionOperationTypes.Create), ct);
        if (!await GovernedCatalogCommand.NeedsGovernanceAsync(GovernanceDb, nameof(CertificationCampaign), operations, ct)) return null;
        var before = ScheduleState(campaign);
        var after = before.DeepClone().AsObject();
        after["name"] = campaign.Name;
        before["name"] = campaign.Name;
        if (action == "CertificationCampaignManualExecution")
        {
            before["manualExecutionRequested"] = false;
            after["manualExecutionRequested"] = true;
        }
        if (action is "CertificationCampaignScheduled" or "CertificationCampaignRescheduled"
            or "CertificationCampaignRecurrenceActivated" or "CertificationCampaignRecurrenceRescheduled")
        {
            foreach (var property in body.EnumerateObject().Where(x => before.ContainsKey(x.Name)
                && x.Name is not "status" and not "schedule" and not "name"))
                after[property.Name] = JsonNode.Parse(property.Value.GetRawText());
            if (action is "CertificationCampaignScheduled" or "CertificationCampaignRescheduled")
                after["startAt"] = JsonSerializer.SerializeToNode(DateProp(body, "startAt", await _systemTimeZone.GetAsync(ct)), DraftUpdateJson);
        }
        after["status"] = action switch
        {
            "CertificationCampaignManualExecution" => campaign.Status,
            "CertificationCampaignCancelled" or "CertificationCampaignRecurrenceCancelled" => CertificationCampaignStatuses.Cancelled,
            "CertificationCampaignRecurrencePaused" => CertificationCampaignStatuses.Paused,
            _ => CertificationCampaignStatuses.Scheduled
        };
        after["schedule"] = action == "CertificationCampaignStarted" ? "RunNow"
            : action is "CertificationCampaignScheduled" or "CertificationCampaignRescheduled" ? "Once" : campaign.Schedule;
        if (action is "CertificationCampaignRecurrenceActivated" or "CertificationCampaignRecurrenceRescheduled")
        {
            var definition = CertificationWorkbenchRecurrenceDefinitionReader.Read(body).Definition!;
            if (action == "CertificationCampaignRecurrenceActivated" || !CertificationWorkbenchRecurrenceState.SameRecurrence(campaign, definition))
            {
                var first = CertificationRecurrenceSchedule.GetOccurrence(definition, 1, await _systemTimeZone.GetAsync(ct))!;
                after["schedule"] = CertificationRecurrenceSchedule.ToCronExpression(definition);
                after["startAt"] = JsonSerializer.SerializeToNode(first.OccursAtUtc, DraftUpdateJson);
                after["nextOccurrenceAt"] = JsonSerializer.SerializeToNode(first.OccursAtUtc, DraftUpdateJson);
                after["endDate"] = null;
                after["recurrenceGeneratedOccurrences"] = 0;
                after["recurrenceRevision"] = campaign.RecurrenceRevision + 1;
            }
        }
        if (action.Contains("Recurrence", StringComparison.Ordinal))
            after["recurrenceStatus"] = action == "CertificationCampaignRecurrencePaused" ? CertificationCampaignRecurrenceStatuses.Paused
                : action == "CertificationCampaignRecurrenceCancelled" ? CertificationCampaignRecurrenceStatuses.Cancelled
                : CertificationCampaignRecurrenceStatuses.Active;
        var command = new CertificationCampaignGovernedScheduleCommand(action, body.GetRawText(),
            CampaignDefinition(campaign, action == "CertificationCampaignManualExecution"));
        var tasks = _tasks ?? new AccessChangeTaskApplicationService(GovernanceDb, _currentSysUser);
        var operationReason = body.TryGetProperty("reason", out var reasonValue) && reasonValue.ValueKind == JsonValueKind.String
            ? reasonValue.GetString() : null;
        var task = await GovernedCatalogCommand.PrepareAsync(GovernanceDb, tasks, _audit, campaign, before, after, null, operations,
            JsonSerializer.Serialize(command, GovernedCatalogCommand.Json), action == "CertificationCampaignManualExecution"
                ? "Ejecutar Campaña de Certificación sin modificar su agenda" : "Modificar agenda efectiva de Campaña de Certificación", operationReason, ct,
            requiredResourcePermissions: requiredPermissions);
        return UseCaseResponse.Accepted(new
        {
            message = task.ApprovalRequirements.Any(x => x.RequiredApprovalCount > 0 && x.Status != "Approved")
                ? "Se solicitó la aprobación para realizar el cambio de la Campaña."
                : "El cambio de la Campaña quedó registrado para su ejecución gobernada.",
            campaign = CertificationWorkbenchRecurrenceProjector.RecurrenceCampaignResponse(campaign), governedTask = task,
            job = (object?)null, queueItem = (object?)null
        });
    }

    // El avance de una ocurrencia no cambia la definición autorizada de la recurrencia.
    private static string CampaignDefinition(CertificationCampaign campaign, bool additionalExecution = false)
    {
        var state = ScheduleState(campaign);
        if (additionalExecution || !string.IsNullOrWhiteSpace(campaign.RecurrenceFrequency) && campaign.Status != CertificationCampaignStatuses.Draft)
            foreach (var key in new[] { "startAt", "endDate", "status", "nextOccurrenceAt", "recurrenceGeneratedOccurrences" }) state.Remove(key);
        return JsonSerializer.Serialize(new
        {
            campaign.Code, campaign.Name, campaign.Description, campaign.Type, campaign.ScopeJson, campaign.CompanyId,
            campaign.OwnerPersonId, campaign.SourceCertificationCampaignId, campaign.VersionNumber, Schedule = state
        }, GovernedCatalogCommand.Json);
    }

    private async Task<UseCaseResponse?> ValidateRecurrenceResumptionAsync(CertificationCampaign campaign, CancellationToken ct)
        => (await new CertificationWorkbenchCampaignSchedulingScopeValidator(_scopeBuilder, _campaignOwnerService)
            .ValidateAsync(campaign, "No hay conectores activos para reanudar el alcance aprobado de la Campaña.", ct)).Error;

    public Task ApplyScheduleByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(GovernanceDb, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(GovernanceDb, ct);
            var (task, snapshot, checkpoint) = await GovernedCatalogCommand.ReadAsync(GovernanceDb, taskId, nameof(CertificationCampaign),
                [ExecutionOperationTypes.Schedule, ExecutionOperationTypes.Create, ExecutionOperationTypes.RunManually,
                    ExecutionOperationTypes.PauseSchedule, ExecutionOperationTypes.ResumeSchedule, ExecutionOperationTypes.CancelSchedule], ct);
            if (checkpoint.Applied) return;
            var campaign = await GovernanceDb.CertificationCampaigns.SingleAsync(x => x.Id == task.EntityId, ct);
            await GovernanceDb.Entry(campaign).ReloadAsync(ct);
            using var payload = JsonDocument.Parse(task.PayloadJson);
            var command = JsonSerializer.Deserialize<CertificationCampaignGovernedScheduleCommand>(
                payload.RootElement.GetProperty("modelDefinitionJson").GetString()!, GovernedCatalogCommand.Json)
                ?? throw new InvalidOperationException("La Campaña no conserva su intención de agenda.");
            GovernedModelUpdateIntent.RequireSameJson(CampaignDefinition(campaign,
                command.Action == "CertificationCampaignManualExecution"), command.BeforeDefinitionJson);
            using var originalRequest = JsonDocument.Parse(command.RequestJson);
            checkpoint.RequireOperations(ScheduleOperations(campaign, command.Action, originalRequest.RootElement));
            var noticeOperations = ScheduleOperations(campaign, command.Action, originalRequest.RootElement);
            var noticeBefore = await CatalogResponsibilityNotice.ReadAsync(GovernanceDb, campaign, ct);
            if (command.Action != "CertificationCampaignManualExecution"
                && (string.IsNullOrWhiteSpace(campaign.RecurrenceFrequency) || campaign.Status == CertificationCampaignStatuses.Draft))
                checkpoint.RequireVersion(campaign.RowVersion);
            var request = JsonNode.Parse(command.RequestJson)!.AsObject();
            request["rowVersion"] = Convert.ToBase64String(campaign.RowVersion);
            var body = JsonSerializer.SerializeToElement(request, DraftUpdateJson);
            var access = new CertificationWorkbenchCampaignAccessService(_db, _currentSysUser, _currentActorResolver, campaign.Id);
            var queue = new CertificationWorkbenchCampaignQueueService(_db, _queue, task.Id);
            var blocked = await queue.ValidateCampaignMutationAsync(campaign.Id, ct);
            if (blocked is not null) throw new ScheduleCommandRejectedException(blocked);
            var scope = new CertificationWorkbenchCampaignSchedulingScopeValidator(_scopeBuilder, _campaignOwnerService);
            var once = new CertificationWorkbenchOneTimeSchedulingService(_db, _systemTimeZone, _currentSysUser, access, queue, scope);
            var recurring = new CertificationWorkbenchRecurrenceSchedulingService(_db, _currentSysUser,
                new CertificationWorkbenchRecurrenceRequestValidator(_systemTimeZone), access, queue, scope);
            var controls = new CertificationWorkbenchRecurrenceControlService(_db, _systemTimeZone, _currentSysUser, access, queue);
            var response = command.Action switch
            {
                "CertificationCampaignStarted" => await ActivateRunDraftAsync(campaign, body, queue, scope, null, ct),
                "CertificationCampaignManualExecution" => await ExecuteAdditionalRunAsync(campaign, body, queue, scope, null, ct),
                "CertificationCampaignScheduled" => await once.ScheduleDraftAsync(campaign, body, ct),
                "CertificationCampaignRescheduled" => await once.ReprogramAsync(campaign.PublicId, body, ct),
                "CertificationCampaignCancelled" => await once.CancelAsync(campaign.PublicId, body, ct),
                "CertificationCampaignRecurrenceActivated" => await recurring.ScheduleDraftAsync(campaign, body, ct),
                "CertificationCampaignRecurrenceRescheduled" => await recurring.ReprogramAsync(campaign.PublicId, body, ct),
                "CertificationCampaignRecurrencePaused" => await controls.PauseAsync(campaign.PublicId, body, ct),
                "CertificationCampaignRecurrenceResumed" => await controls.ResumeAsync(campaign.PublicId, body, ct, ValidateRecurrenceResumptionAsync),
                "CertificationCampaignRecurrenceCancelled" => await controls.CancelAsync(campaign.PublicId, body, ct),
                _ => throw new InvalidOperationException("La intención de agenda no está reconocida.")
            };
            if ((int)response.Status >= 400)
                throw new InvalidOperationException(StringProp(JsonSerializer.SerializeToElement(response.Value), "message")
                    ?? "La Campaña ya no permite aplicar la intención de agenda aprobada.");
            var outcome = JsonSerializer.SerializeToElement(response.Value);
            if (outcome.TryGetProperty("job", out var job) && job.ValueKind == JsonValueKind.Object
                && job.TryGetProperty("id", out var publicId) && publicId.TryGetGuid(out var jobId))
            {
                var execution = await ExecutionQueueDependencyQuery.ReadCommitted(GovernanceDb).SingleAsync(x => x.PublicId == jobId, ct);
                execution.RequestedBySysUserId = task.RequestedBySysUserId;
                await GovernanceDb.SaveChangesAsync(ct);
            }
            var inheritedReason = OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)
                ?? throw new InvalidOperationException("La agenda aprobada no conserva la procedencia de Motivo.");
            var auditBefore = JsonNode.Parse(snapshot.BeforeJson)!.AsObject();
            var auditAfter = ScheduleState(campaign);
            await _audit.WriteOperationChangeAsync(command.Action, nameof(CertificationCampaign), campaign.PublicId,
                auditBefore, auditAfter, new { TaskId = task.PublicId, Outcome = outcome },
                inheritedReason.Reason, inheritedReason.Context, ct,
                message: "Se aplicó la intención de agenda aprobada, conservando las ejecuciones históricas.");
            await checkpoint.CompleteAsync(GovernanceDb, [], ct);
            // Activar una ejecución tiene sus hitos en el trabajo real; la agenda es un hecho aparte.
            if (!noticeOperations.Contains(ExecutionOperationTypes.RunManually))
                await CatalogResponsibilityNotice.CaptureAppliedAsync(GovernanceDb, campaign, noticeOperations, ct, taskId, noticeBefore);
        }, cancellationToken, IsolationLevel.Serializable);
}
