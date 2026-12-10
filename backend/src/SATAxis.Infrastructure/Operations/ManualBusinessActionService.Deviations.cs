using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.Auth;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ManualBusinessActionService
{
    public async Task<OperationReasonPrompt> PreviewRemediationReasonAsync(CreateAccessRemediationRequest request,
        CancellationToken cancellationToken = default, Guid? requester = null)
    {
        var preview = await remediation.PreviewCreationAsync(request, cancellationToken);
        await RequireRemediationPermissionAsync(request, preview, cancellationToken);
        var reason = await ResolveRemediationReasonAsync(request, preview, cancellationToken);
        if (!reason.RequiredByApproval || !requester.HasValue) return reason;
        var requesterId = await ApprovalPreviewPresentation.RequireRequesterAsync(db, requester.Value, cancellationToken);
        var operation = AccessApprovalPolicyState.From(preview).Operation;
        var item = new ExecutionQueueItem
        {
            EntityType = preview.AccessDeviationId.HasValue ? nameof(AccessDeviation) : nameof(CertificationItem),
            EntityId = preview.AccessDeviationId ?? preview.CertificationItemId,
            JobType = ExecutionQueueTypes.OperationalCatalogLifecycle,
            OperationType = operation,
            RequestedBySysUserId = requesterId,
            PayloadJson = "{}"
        };
        var model = await new ModelApprovalPreview(db).ReadAsync(item, [new(nameof(AccessDeviation), operation)], cancellationToken);
        var flows = model.Flows.ToList();
        if (preview.ApprovalLevelsForNewWorkflow is { Count: > 0 } levels)
        {
            var resolution = await new ContextualApproverResolver(db).ResolveAccessAsync(preview, levels, requesterId, cancellationToken);
            var label = operation == ExecutionOperationTypes.Grant ? "Asignar acceso" : "Revocar acceso";
            flows.Add(await ApprovalPreviewPresentation.ReadAsync(db, $"{label} · Política de acceso",
                preview.EffectiveGovernancePolicyName, levels.Count, resolution, cancellationToken));
        }
        return reason with { ApprovalPreview = new(flows) };
    }

    private async Task<(string Operation, IReadOnlyList<string> Keys)> RequireRemediationPermissionAsync(
        CreateAccessRemediationRequest request, AccessRemediationTask preview, CancellationToken ct)
    {
        var deviationType = await db.AccessDeviations.AsNoTracking().Where(x => x.Id == preview.AccessDeviationId)
            .Select(x => x.DeviationType).SingleOrDefaultAsync(ct);
        var operation = AccessRemediationTaskService.NormalizeRemediationOperation(request.RemediationType, request.RecommendedAction, deviationType);
        var key = preview.TechnicalRoleId is null && preview.TechnicalPermissionId is null
            ? AccessOperationPermissions.Review : ResourcePermissionCatalog.Key(nameof(AccessDeviation), operation);
        string[] keys = preview.AccessDeviationId.HasValue ? [AccessDeviationPermissions.Read, key] : [key];
        await permissions.RequireAsync(keys, ct);
        return (operation, keys);
    }

    private async Task<OperationReasonPrompt> ResolveRemediationReasonAsync(
        CreateAccessRemediationRequest request, AccessRemediationTask preview, CancellationToken ct)
    {
        if (preview.Id > 0 || preview.TechnicalRoleId is null && preview.TechnicalPermissionId is null)
            return new(nameof(OperationReasonMode.Hidden), false);

        var deviationType = await db.AccessDeviations.AsNoTracking()
            .Where(x => x.Id == preview.AccessDeviationId).Select(x => x.DeviationType).SingleOrDefaultAsync(ct);
        var operation = AccessRemediationTaskService.NormalizeRemediationOperation(request.RemediationType, request.RecommendedAction, deviationType);
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(db, [new(nameof(AccessDeviation), operation)],
            preview.RequiresJustification, ct);
        return new(requirements.EffectiveMode.ToString(),
            preview.RequiredApprovalCount > 0 || requirements.Intentions.Any(x => x.Resolution.RequiredByApproval));
    }

    public Task<AccessRemediationRequestResult> RequestRemediationAsync(CreateAccessRemediationRequest request, CancellationToken cancellationToken = default)
        => TransactionAsync<AccessRemediationRequestResult>(async ct =>
        {
            var preview = await remediation.PreviewCreationAsync(request, ct);
            var (operation, requiredPermissions) = await RequireRemediationPermissionAsync(request, preview, ct);
            if (preview.Id > 0)
            {
                var existing = await remediation.CreateAsync(request, ct);
                return new(existing.PublicId, null, "La remediación ya estaba registrada; conserva su autorización y su estado.");
            }
            if (preview.TechnicalRoleId is null && preview.TechnicalPermissionId is null)
            {
                var review = await remediation.CreateAsync(request, ct);
                return new(review.PublicId, null, "Se registró la revisión del hallazgo.");
            }
            var reasonRule = await ResolveRemediationReasonAsync(request, preview, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(request.Justification,
                Enum.Parse<OperationReasonMode>(reasonRule.Mode)) ?? string.Empty;
            request = request with { Justification = reason };
            var deviation = await db.AccessDeviations.SingleOrDefaultAsync(x => x.Id == preview.AccessDeviationId && !x.IsDeleted, ct);
            var command = new RemediationCommand(request with { InternalOriginExecutionQueueItemId = null }, preview.PersonId,
                preview.AccountId, preview.BusinessApplicationId, preview.ConnectorId, preview.TechnicalRoleId, preview.TechnicalPermissionId);
            var before = deviation is not null ? await DeviationReviewAsync(deviation, "Sin solicitar", ct)
                : new DeviationReview("Ítem de Certificación", "Acceso identificado en la Certificación", preview.PersonId,
                    await PublicIdAsync<Person>(preview.PersonId, ct), await PublicIdAsync<Account>(preview.AccountId, ct),
                    await PublicIdAsync<BusinessApplication>(preview.BusinessApplicationId, ct), await PublicIdAsync<Connector>(preview.ConnectorId, ct),
                    await PublicIdAsync<TechnicalRole>(preview.TechnicalRoleId, ct), await PublicIdAsync<TechnicalPermission>(preview.TechnicalPermissionId, ct), "Open", "Sin solicitar", "");
            var after = before with { RequestedOperation = operation == ExecutionOperationTypes.Grant ? "Asignar acceso" : "Revocar acceso",
                Justification = request.Justification.Trim() };
            var people = preview.PersonId.HasValue ? new[] { preview.PersonId.Value } : [];
            AccessChangeTaskDto? proposal;
            if (deviation is not null) proposal = await PrepareAsync(deviation, operation, reason, before, after, command, people, ct, requiredPermissions: requiredPermissions);
            else
            {
                var item = await db.CertificationItems.SingleOrDefaultAsync(x => x.Id == preview.CertificationItemId && !x.IsDeleted, ct)
                    ?? throw new InvalidOperationException("La operación requiere un Desvío o Ítem de Certificación vigente.");
                proposal = await PrepareAsync(item, operation, reason, before, after, command, people, ct, nameof(AccessDeviation), requiredPermissions: requiredPermissions);
            }
            if (proposal is not null) return new(null, proposal, PendingMessage(proposal));
            var task = await remediation.CreateAsync(request, ct);
            return new(task.PublicId, null, "Se registró la remediación. Se conservan los controles específicos del acceso.");
        }, cancellationToken);

    public async Task<UseCaseResponse> RequestDeviationDecisionAsync(Guid id, string operation, AccessDeviationActionRequest request,
        CancellationToken cancellationToken = default)
    {
        ModelChangeRequest? local = null;
        var response = await TransactionAsync(async ct =>
        {
            if (operation is not (ExecutionOperationTypes.AcceptRisk or ExecutionOperationTypes.MarkFalsePositive))
                return UseCaseResponse.BadRequest("La resolución solicitada no es válida.");
            string[] requiredPermissions = [AccessDeviationPermissions.Read, ResourcePermissionCatalog.Key(nameof(AccessDeviation), operation)];
            await permissions.RequireAsync(requiredPermissions, ct);
            Validator.ValidateObject(request, new ValidationContext(request), true);
            OperationReasonRules.NormalizeAndValidate(request.Comment, OperationReasonMode.Required);
            if (request.AssignedSysUserPublicId.HasValue || request.DueDate.HasValue)
                throw new ValidationException("La resolución no puede cambiar el responsable ni el vencimiento del Desvío.");
            var deviation = await db.AccessDeviations.SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, ct);
            if (deviation is null) return UseCaseResponse.NotFound("No se encontró el Desvío.");
            await ConsoleUpdateExecution.RequireCurrentVersionAsync(db.Entry(deviation), ct);
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), deviation.RowVersion);
            var acceptRisk = operation == ExecutionOperationTypes.AcceptRisk;
            var resolvedStatus = acceptRisk ? AccessDeviationStatuses.AcceptedRisk : AccessDeviationStatuses.FalsePositive;
            if (deviation.Status != resolvedStatus)
            {
                await RequireOpenDeviationAsync(deviation, ct);
                var before = await DeviationReviewAsync(deviation, "Sin solicitar", ct);
                var after = before with { Status = resolvedStatus,
                    RequestedOperation = acceptRisk ? "Aceptar riesgo" : "Marcar como falso positivo",
                    Justification = request.Comment.Trim() };
                var proposal = await PrepareAsync(deviation, operation, request.Comment.Trim(), before, after,
                    new DeviationDecisionCommand(id, request), deviation.PersonId.HasValue ? [deviation.PersonId.Value] : [], ct,
                    registerDecision: value => local = value, requiredPermissions: requiredPermissions);
                if (proposal is not null)
                    return UseCaseResponse.Ok((await publicBoundary.ToResponseAsync(deviation, ct)) with { GovernedTask = proposal });
            }
            // Una decisión ya aplicada sólo admite repetir exactamente la misma resolución, sin registrar otra tarea.
            var applied = acceptRisk
                ? await reconciliation.AcceptRiskAsync(id, request, ct) : await reconciliation.MarkFalsePositiveAsync(id, request, ct);
            return UseCaseResponse.Ok(await publicBoundary.ToResponseAsync(applied!, ct));
        }, cancellationToken);
        if (local?.Status != ModelChangeRequestStatuses.Accepted) return response;
        var service = (AccessChangeTaskApplicationService)tasks;
        var result = await service.ApplyAtSaveAsync(local,
            (value, token) => ApplyLocalDecisionAsync(db, audit, value, token), cancellationToken);
        var current = await db.AccessDeviations.AsNoTracking().SingleAsync(x => x.Id == result.EntityId, cancellationToken);
        return UseCaseResponse.Ok((await publicBoundary.ToResponseAsync(current, cancellationToken)) with
            { GovernedTask = await service.LocalDetailAsync(result, cancellationToken) });
    }

    private async Task<ManualBusinessActionExecutionResult> ApplyDeviationAsync(ExecutionQueueItem task, string definition,
        GovernedCommandApplicationCheckpoint checkpoint, OperationReasonContext reasonContext, CancellationToken ct)
    {
        var deviation = task.EntityType == nameof(AccessDeviation)
            ? await db.AccessDeviations.SingleAsync(x => x.Id == task.EntityId && !x.IsDeleted, ct) : null;
        if (deviation is not null)
        {
            await db.Entry(deviation).ReloadAsync(ct);
            checkpoint.RequireVersion(deviation.RowVersion);
            await RequireOpenDeviationAsync(deviation, ct);
        }
        else
        {
            var item = await db.CertificationItems.SingleAsync(x => x.Id == task.EntityId && !x.IsDeleted, ct);
            checkpoint.RequireVersion(item.RowVersion);
        }
        if (task.OperationType is ExecutionOperationTypes.Grant or ExecutionOperationTypes.Revoke)
        {
            var command = JsonSerializer.Deserialize<RemediationCommand>(definition, Json)
                ?? throw new InvalidOperationException("La tarea no conserva la remediación aprobada.");
            var preview = await remediation.PreviewCreationAsync(command.Request, ct);
            var operation = AccessRemediationTaskService.NormalizeRemediationOperation(command.Request.RemediationType,
                command.Request.RecommendedAction, deviation?.DeviationType);
            if ((deviation is not null ? preview.AccessDeviationId != deviation.Id : preview.CertificationItemId != task.EntityId) || operation != task.OperationType
                || command.PersonId != preview.PersonId || command.AccountId != preview.AccountId
                || command.ApplicationId != preview.BusinessApplicationId || command.ConnectorId != preview.ConnectorId
                || command.TechnicalRoleId != preview.TechnicalRoleId || command.TechnicalPermissionId != preview.TechnicalPermissionId)
                throw new InvalidOperationException("El hallazgo ya no conserva la Identidad, Cuenta o acceso de la operación aprobada.");
            var child = await remediation.CreateAsync(command.Request with { InternalOriginExecutionQueueItemId = task.Id }, ct);
            return new("Se autorizó la remediación. La ejecución conserva las aprobaciones específicas del acceso y su verificación.", child.PublicId);
        }
        var decision = JsonSerializer.Deserialize<DeviationDecisionCommand>(definition, Json)
            ?? throw new InvalidOperationException("La tarea no conserva la resolución aprobada.");
        if (deviation is null || decision.Id != deviation.PublicId) throw new InvalidOperationException("La resolución no corresponde al Desvío aprobado.");
        var decisionRequest = decision.Request with { InternalOperationReasonContext = reasonContext };
        if (task.OperationType == ExecutionOperationTypes.AcceptRisk)
            await reconciliation.AcceptRiskAsync(decision.Id, decisionRequest, ct);
        else await reconciliation.MarkFalsePositiveAsync(decision.Id, decisionRequest, ct);
        return new(task.OperationType == ExecutionOperationTypes.AcceptRisk ? "Se aceptó el riesgo del Desvío." : "Se marcó el Desvío como falso positivo.");
    }

    private async Task RequireOpenDeviationAsync(AccessDeviation deviation, CancellationToken ct)
    {
        if (deviation.Status is AccessDeviationStatuses.Closed or AccessDeviationStatuses.Remediated or AccessDeviationStatuses.AcceptedRisk or AccessDeviationStatuses.FalsePositive)
            throw new InvalidOperationException("El Desvío ya está resuelto; no puede reemplazarse su resolución.");
        if ((await AccessDeviationRemediationQuery.ReadAsync(db, deviation, deviation.CertificationItemId, ct)).BlocksDecision)
            throw new InvalidOperationException("El hallazgo tiene una remediación pendiente; conserva su autorización y debe continuarse desde esa tarea.");
    }

    private async Task<DeviationReview> DeviationReviewAsync(AccessDeviation value, string operation, CancellationToken ct)
        => new(value.DeviationNumber, value.Description, value.PersonId,
            await PublicIdAsync<Person>(value.PersonId, ct),
            await PublicIdAsync<Account>(value.AccountId, ct),
            await PublicIdAsync<BusinessApplication>(value.BusinessApplicationId, ct),
            await PublicIdAsync<Connector>(value.ConnectorId, ct),
            await PublicIdAsync<TechnicalRole>(value.TechnicalRoleId, ct),
            await PublicIdAsync<TechnicalPermission>(value.TechnicalPermissionId, ct),
            value.Status, operation, value.ResolutionNotes);

    private sealed record DeviationReview(string Name, string Description, long? PersonInternalId, Guid? PersonId,
        Guid? AccountId, Guid? BusinessApplicationId, Guid? ConnectorId, Guid? TechnicalRoleId,
        Guid? TechnicalPermissionId, string Status, string RequestedOperation, string Justification);
    private sealed record RemediationCommand(CreateAccessRemediationRequest Request, long? PersonId, long? AccountId,
        long? ApplicationId, long? ConnectorId, long? TechnicalRoleId, long? TechnicalPermissionId);
    private sealed record DeviationDecisionCommand(Guid Id, AccessDeviationActionRequest Request);
}
