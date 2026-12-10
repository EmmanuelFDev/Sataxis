using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using SATAxis.Application.Abstractions;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccessChangeTaskApplicationService
{
    internal Guid? ModelSubmissionKey => _currentSysUser.ModelSubmissionKey;

    public async Task<ModelSubmissionReceipt?> FindSubmissionAsync(Guid key, CancellationToken ct)
    {
        if (key == Guid.Empty) return null;
        var actor = await ResolveCurrentApproverAsync(ct);
        if (actor.SysUserId is not long userId) return null;
        var receipt = await _db.ModelChangeRequests.AsNoTracking()
            .Where(x => !x.IsDeleted && x.SubmissionKey == key && x.RequestedBySysUserId == userId)
            .Select(x => new { x.PublicId, x.Status, x.ApprovalStatus, x.PayloadJson })
            .SingleOrDefaultAsync(ct);
        if (receipt is null) return null;
        return new(receipt.PublicId, receipt.Status, receipt.ApprovalStatus)
        {
            Proof = ReadPayloadJson(receipt.PayloadJson, "submissionProof")
        };
    }

    // Sólo para productores internos. El llamador valida el contrato de la entidad y sus
    // permisos antes de conservar la propuesta. Una reserva de alta comparte esta transacción.
    internal Task<ModelChangeRequest> RegisterLocalAsync<T>(T entity, PrepareEntityAccessChangeTaskRequest command,
        Guid submissionKey, CancellationToken ct) where T : BaseEntity
        => SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            command = await WithFormalResourcePermissionsAsync(command, token);
            if (!LocalModelChangeCatalog.Matches(command) || command.AvailableAt.HasValue
                || command.EntityType != typeof(T).Name || command.EntityId != entity.Id
                || command.InternalOperationReasonContext is not null || submissionKey == Guid.Empty)
                throw new InvalidOperationException("La operación no admite registro directo en la API.");
            if (ValidateSnapshotContract(command.BeforeJson, command.AfterJson, command.OperationType,
                    command.EntityType, command.OperationVariant) is { } invalid)
                throw new ValidationException(invalid);

            await AcquireModelRegistrationLockAsync(token);
            var actor = await ResolveCurrentApproverAsync(token);
            if (actor.SysUserId is not long userId || actor.PublicId is not Guid human)
                throw new InvalidOperationException("No se pudo identificar al solicitante del cambio.");
            var operations = command.OperationTypes ?? [command.OperationType];
            var before = command.BeforeJson ?? "{}";
            var after = command.AfterJson ?? "{}";
            var intent = JsonSerializer.SerializeToNode(new
            {
                command.EntityType, command.EntityId, command.JobType, command.OperationVariant, operations,
                command.BaseRowVersion, command.UpdateIntent, command.Reason, command.ModelDefinitionJson,
                before = ChangeReferenceNames.Parse(before), after = ChangeReferenceNames.Parse(after),
                people = command.PersonIds?.Distinct().Order().ToArray()
            })!.AsObject();
            if (command.PolicyScopes is not null)
                intent["policyScopes"] = JsonSerializer.SerializeToNode(command.PolicyScopes, GovernedCatalogCommand.Json);
            if (command.ApprovalTargetScopes is not null)
                intent["approvalTargetScopes"] = JsonSerializer.SerializeToNode(command.ApprovalTargetScopes, GovernedCatalogCommand.Json);
            var intentHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(intent.ToJsonString());
            var existing = await _db.ModelChangeRequests.Include(x => x.Snapshot)
                .SingleOrDefaultAsync(x => x.RequestedBySysUserId == userId && x.SubmissionKey == submissionKey, token);
            if (existing is not null)
            {
                if (existing.IntentHash != intentHash)
                    throw new ResourceVersionConflictException("La clave de envío ya corresponde a otro cambio.");
                return existing;
            }
            if (command.OperationType != ExecutionOperationTypes.Create && command.BaseRowVersion is not null)
                UpdateVersion.RequireMatch(command.BaseRowVersion, entity.RowVersion);
            var supportsDelta = command.OperationType == ExecutionOperationTypes.UpdateAttributes
                && command.UpdateIntent is { ChangedProperties.Count: > 0 } changes
                && (command.EntityType == nameof(Company)
                    || command.EntityType == nameof(Person) && command.OperationVariant == LocalPersonProfileVariant
                        && ModelFieldDelta.IsContactOrNotes(changes)
                    || ModelFieldDelta.ProfileFields(command.EntityType) is { } fields
                        && (command.EntityType != nameof(CertificationCampaign)
                            || command.OperationVariant == "CampaignDraft" && changes.ChangedProperties.Count == 1)
                        && (command.EntityType != nameof(BusinessApplication)
                            || command.OperationVariant == BusinessApplicationManagementService.LocalProfileVariant)
                        && (command.EntityType is not (nameof(TechnicalRole) or nameof(TechnicalPermission)
                            or nameof(Connector) or nameof(TechnicalConnection)) || command.OperationVariant == LocalDescriptiveModelChange.Variant)
                        && changes.ChangedProperties.All(fields.Contains));
            var admission = await ModelChangeAdmissionGuard.RequireProposalAsync(_db, command, token, supportsDelta);
            var payload = JsonSerializer.SerializeToNode(new
            {
                action = command.Summary, entityType = command.EntityType, entityId = command.EntityId,
                operationType = command.OperationType, operationTypes = operations, operationVariant = command.OperationVariant,
                jobType = command.JobType, beforeJson = before, afterJson = after, baseRowVersion = command.BaseRowVersion,
                updateIntent = command.UpdateIntent, modelDefinitionJson = command.ModelDefinitionJson,
                personIds = command.PersonIds ?? [], modelAdmission = admission, execute = true, dryRun = false
            })!.AsObject();
            if (supportsDelta)
            {
                payload["fieldDeltaVersion"] = 1;
                if (entity is MatrixTemplate) payload["templateParts"] = true;
                if (command.OperationVariant == LocalDescriptiveModelChange.Variant || entity is CertificationCampaign)
                    payload["profileContext"] = ModelFieldDelta.ProfileContext(_db, entity);
            }
            if (entity is SysUser user && command.OperationType != ExecutionOperationTypes.Create)
                payload["userContext"] = UserReferenceVersion.Capture(user, true);
            if (command.PolicyScopes is not null)
                payload["policyScopes"] = JsonSerializer.SerializeToNode(command.PolicyScopes, GovernedCatalogCommand.Json);
            if (command.RequiredResourcePermissionKeys is not null)
                payload[ResourcePermissionApprovalGuard.PayloadProperty] = JsonSerializer.SerializeToNode(command.RequiredResourcePermissionKeys);
            if (command.ApprovalTargetScopes is not null)
                payload["approvalTargetScopes"] = JsonSerializer.SerializeToNode(command.ApprovalTargetScopes, GovernedCatalogCommand.Json);
            var requirements = await FreezeApprovalRequirementsAsync(command.EntityType, command.OperationType, payload, token);
            if (requirements.Count == 0 || requirements.Any(x => x.RequiredApprovalCount > 0 && x.PolicyId is null))
                throw new InvalidOperationException("Falta una política activa para autorizar la operación.");
            var scopes = requirements.Select(r => new ModelChangePolicyScope(r.EntityType!, r.OperationType)).ToArray();
            var reasonRules = await OperationReasonPolicyResolver.ResolveAsync(_db, scopes, false, token);
            var reason = OperationReasonRules.NormalizeAndValidate(command.Reason, reasonRules.EffectiveMode);
            var absent = string.IsNullOrWhiteSpace(reason);
            var reasonContext = new OperationReasonContext(absent ? "Absent" : "HumanCaptured", "Human", human,
                absent ? "None" : "Human", absent ? null : human, null, reasonRules.EffectiveMode == OperationReasonMode.Required);
            var count = requirements.Sum(r => r.RequiredApprovalCount);
            if (_currentSysUser.ModelSubmissionProof is { } proof)
                payload["submissionProof"] = proof;
            payload["requiredApprovalCount"] = count;
            payload["reason"] = reason;
            payload["reasonRequirements"] = JsonSerializer.SerializeToNode(reasonRules);
            payload["reasonContext"] = JsonSerializer.SerializeToNode(reasonContext, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var frozen = payload.ToJsonString();
            var names = await ChangeReferenceNames.Empty.CaptureMissingAsync(new EfApplicationDataSession(_db),
                ChangeReferenceNames.ReferencesIn(ChangeReferenceNames.Parse(before))
                    .Concat(ChangeReferenceNames.ReferencesIn(ChangeReferenceNames.Parse(after))), token);
            var request = new ModelChangeRequest
            {
                EntityType = command.EntityType, EntityId = entity.Id, OperationType = command.OperationType,
                RequestedBySysUserId = userId, RequestSource = "UI", CorrelationId = Guid.NewGuid().ToString("N"),
                SubmissionKey = submissionKey, IntentHash = intentHash, PolicyScopesJson = payload["businessPolicyScopes"]!.ToJsonString(),
                PayloadJson = frozen, ResourceKeysJson = JsonSerializer.Serialize(admission.Scopes),
                Status = count == 0 ? ModelChangeRequestStatuses.Accepted : ModelChangeRequestStatuses.PendingApproval,
                ApprovalStatus = count == 0 ? ModelChangeApprovalStatuses.NotRequired : ModelChangeApprovalStatuses.Pending,
                Snapshot = new()
                {
                    BeforeJson = before, AfterJson = after, ChangeReferenceNamesJson = names.Write(),
                    BaseSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(before),
                    ApplicationCheckpointJson = JsonSerializer.Serialize(new
                    {
                        rowVersion = Convert.ToBase64String(entity.RowVersion),
                        payloadHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(frozen)
                    })
                }
            };
            _db.ModelChangeRequests.Add(request);
            await _db.SaveChangesAsync(token);
            _currentSysUser.MarkLocalSubmission(command.EntityType);
            return request;
        }, ct, IsolationLevel.Serializable);

    internal async Task<AccessChangeTaskDto> LocalDetailAsync(ModelChangeRequest request, CancellationToken ct)
    {
        var snapshot = request.Snapshot ?? await _db.ModelChangeSnapshots.AsNoTracking()
            .SingleAsync(x => x.ModelChangeRequestId == request.Id, ct);
        var jobId = request.ExecutionQueueItemId.HasValue
            ? await _db.ExecutionQueueItems.Where(x => x.Id == request.ExecutionQueueItemId)
                .Select(x => (Guid?)x.PublicId).SingleAsync(ct) : null;
        var actor = await ResolveCurrentApproverAsync(ct);
        var roles = await new NotificationAccessPolicy(_db, _currentSysUser).RolesAsync(actor.SysUserId ?? 0, ct);
        var context = await NotificationCatalogContext.ForRequestAsync(_db, request, ct);
        context = await new NotificationEventSummaryQuery(_db, roles).EnrichRequestResourceAsync(context, request, snapshot, ct);
        context = context with { RequestReason = ReadPayloadJson(request.PayloadJson, "reason") ?? "" };
        var dto = LocalDto(request, snapshot, jobId, context) with
        {
            Resources = await new NotificationResourceLinkQuery(_db, roles, actor.SysUserId ?? 0)
                .ReadRequestAsync(request, snapshot, ct),
            PreviousApprovalCycles = await ApprovalFlowQuery.ReadPreviousCyclesAsync(_db,
                ModelChangeApprovalGate.RequestSource, request.PublicId, ct)
        };
        return await WithLocalActionsAsync(request, dto, actor, ct);
    }

    private static AccessChangeTaskDto LocalDto(ModelChangeRequest request, ModelChangeSnapshot snapshot,
        Guid? jobId, SATAxis.Application.Notifications.NotificationContextDto context)
    {
        var applied = request.AppliedAt.HasValue;
        var failed = request.Status == ModelChangeRequestStatuses.Failed;
        var message = failed ? "No se aplicó el cambio. Revise la solicitud antes de reintentar." : "";
        var status = request.Status switch
        {
            ModelChangeRequestStatuses.Accepted => AccessChangeSnapshotStatuses.PendingExecution,
            ModelChangeRequestStatuses.Withdrawn => AccessChangeSnapshotStatuses.Cancelled,
            _ => request.Status
        };
        // Publicar sólo los campos de presentación del comando y sanitizar las fotografías
        // por el mismo contrato que las históricas. El checkpoint queda fuera del DTO.
        using var document = JsonDocument.Parse(request.PayloadJson);
        var payload = document.RootElement;
        var presentation = JsonSerializer.Serialize(new
        {
            action = context.Resource, entityType = request.EntityType, operationType = request.OperationType,
            operationTypes = payload.GetProperty("operationTypes"),
            reason = payload.GetProperty("reason"), requiredApprovalCount = payload.GetProperty("requiredApprovalCount")
        });
        return new AccessChangeTaskDto(request.PublicId, "ModelChangeRequest", request.OperationType, status,
            request.EntityType, null, null, null, "", "", context.Resource, presentation, request.ScheduledAt ?? request.CreatedAt,
            request.CreatedAt, applied ? 100 : 0, 0, 0, message, request.CorrelationId, "{}",
            new(status, SanitizeJsonForPublicContract(snapshot.BeforeJson), SanitizeJsonForPublicContract(snapshot.AfterJson),
                SanitizeJsonForPublicContract(snapshot.ReversalJson), request.CreatedAt, request.AppliedAt, null,
                snapshot.BaseSnapshotHash, snapshot.EffectiveSnapshotHash ?? "", snapshot.Revision, null)
            {
                EffectiveJson = applied && snapshot.EffectiveJson is not null
                    ? SanitizeJsonForPublicContract(snapshot.EffectiveJson) : null
            })
        {
            InternalId = request.Id, ApplicationStatus = request.Status, ApprovalStatus = request.ApprovalStatus,
            ApplicationRowVersion = Convert.ToBase64String(request.RowVersion),
            Executor = jobId.HasValue ? "Worker" : "Api", WorkerJobId = jobId, ChangeContext = context,
            FinishedAt = request.AppliedAt, BusinessOperationLabel = context.Operation
        };
    }

    internal Task<ModelChangeRequest> DecideLocalAsync(Guid id, AccessChangeApprovalDecisionRequest decision,
        bool approve, CancellationToken ct)
        => SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            await AcquireModelRegistrationLockAsync(token);
            var current = await ResolveCurrentApproverAsync(token);
            if (!current.CanApprove || !current.SysUserId.HasValue)
                throw new UnauthorizedAccessException("No tiene permiso para decidir aprobaciones.");
            var request = await _db.ModelChangeRequests.Include(x => x.Snapshot).SingleAsync(x => x.PublicId == id, token);
            await _db.Entry(request).ReloadAsync(token);
            if (request.Status != ModelChangeRequestStatuses.PendingApproval || request.ApprovalStatus != ModelChangeApprovalStatuses.Pending)
                throw new ResourceVersionConflictException("La solicitud ya no está pendiente de aprobación.");
            if (!approve && string.IsNullOrWhiteSpace(decision.Comment))
                throw new ValidationException("Indique el motivo del rechazo.");
            await new ApprovalWorkflowService(_db, _currentSysUser).DecideAsync(ModelChangeApprovalGate.RequestSource, id,
                _currentSysUser, approve, decision.Comment, token, decision.WorkflowId, decision.ExpectedLevel,
                decision.ObligationId, decision.CycleId, decision.RowVersion);
            await _db.SaveChangesAsync(token);
            if (!approve)
            {
                request.Status = ModelChangeRequestStatuses.Rejected;
                request.ApprovalStatus = ModelChangeApprovalStatuses.Rejected;
                request.Snapshot.ApplicationCheckpointJson = null;
            }
            else if (await ModelChangeApprovalGate.IsSatisfiedAsync(_db, request, token))
            {
                await ResourcePermissionApprovalGuard.RequireRequesterAsync(_db, request.PayloadJson, request.RequestedBySysUserId, token);
                request.Status = ModelChangeRequestStatuses.Accepted;
                request.ApprovalStatus = ModelChangeApprovalStatuses.Approved;
                request.ApprovedAt = DateTimeOffset.UtcNow;
            }
            await _db.SaveChangesAsync(token);
            return request;
        }, ct, IsolationLevel.Serializable);
}
