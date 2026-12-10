using System.ComponentModel.DataAnnotations;
using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccessChangeTaskApplicationService
{
    private static bool CanRetryLocal(CurrentApprover actor)
        => actor.SysUserId.HasValue
            && ChangeTaskAuthorization.CanOperate(actor.EffectiveRoles, ChangeTaskAction.Dispatch)
            && ChangeTaskAuthorization.CanOperate(actor.EffectiveRoles, ChangeTaskAction.RetryDispatch);

    private static bool CanWithdrawLocal(ModelChangeRequest request)
        => request.ExecutionQueueItemId is null && request.AppliedAt is null
            && request.Status is ModelChangeRequestStatuses.PendingApproval or ModelChangeRequestStatuses.PendingReason
                or ModelChangeRequestStatuses.Accepted or ModelChangeRequestStatuses.Failed;

    private async Task<AccessChangeTaskDto> WithLocalActionsAsync(ModelChangeRequest request, AccessChangeTaskDto dto,
        CurrentApprover actor, CancellationToken ct)
    {
        var pending = request.Status == ModelChangeRequestStatuses.PendingApproval;
        var rules = await ApprovalRequirementsDtoAsync(ModelChangeApprovalGate.RequestSource, request.PublicId,
            ReadPayloadJson(request.PayloadJson, "jobType") ?? dto.JobType, request.EntityType, request.OperationType,
            request.PayloadJson, pending && actor.CanApprove, actor.SysUserId ?? 0, ct);
        var decide = pending && actor.CanApprove && rules.Any(x => x.CanApprove);
        var withdraw = CanWithdrawLocal(request) && ChangeTaskAuthorization.CanOperate(actor.EffectiveRoles, ChangeTaskAction.Withdraw);
        var retry = request.Status is ModelChangeRequestStatuses.Failed or ModelChangeRequestStatuses.Accepted
            && request.ExecutionQueueItemId is null && !request.AppliedAt.HasValue && CanRetryLocal(actor);
        const string unavailable = "La solicitud no admite esta acción con el estado o los permisos actuales.";
        return dto with
        {
            ApprovalRequirements = rules,
            DecisionCapability = new(decide, decide, decide ? "" : unavailable,
                CanRevert: withdraw, RevertBlockReason: withdraw ? "" : unavailable,
                CanRetryDispatch: retry, RetryDispatchBlockReason: retry ? "" : unavailable)
        };
    }

    private async Task<UseCaseResponse> DecideAndApplyLocalAsync(Guid id, AccessChangeApprovalDecisionRequest decision,
        bool approve, CancellationToken ct)
    {
        var actor = await ResolveCurrentApproverAsync(ct);
        if (!actor.CanApprove || actor.SysUserId is not long userId)
            return UseCaseResponse.Forbidden("No tiene permiso para decidir aprobaciones.");
        var request = await DecideLocalAsync(id, decision, approve, ct);
        if (approve && request.Status == ModelChangeRequestStatuses.Accepted)
            request = await ApplyLocalAsync(request, userId, false, null, ct);
        return UseCaseResponse.Ok(await LocalDetailAsync(request, ct));
    }

    public async Task<UseCaseResponse> ValidateRetryApplicationsAsync(ValidateRetryApplicationsRequest input, CancellationToken ct)
    {
        if (!CanRetryLocal(await ResolveCurrentApproverAsync(ct)))
            return UseCaseResponse.Forbidden("Para reintentar se requiere consultar, despachar y reintentar el despacho.");
        if (input.Items is not { Count: > 0 and <= 200 } items
            || items.Any(x => x is null || x.Id == Guid.Empty || string.IsNullOrWhiteSpace(x.RowVersion))
            || items.Select(x => x.Id).Distinct().Count() != items.Count)
            return UseCaseResponse.BadRequest("Seleccione entre 1 y 200 fichas distintas con su versión.");
        try { OperationReasonRules.NormalizeAndValidate(input.OperationReason, await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, ct)); }
        catch (ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }

        var versions = items.ToDictionary(x => x.Id, x => x.RowVersion);
        var ids = versions.Keys.ToArray();
        var requests = await _db.ModelChangeRequests.AsNoTracking().Include(x => x.Snapshot)
            .Where(x => ids.Contains(x.PublicId) && x.Status == ModelChangeRequestStatuses.Failed
                && x.OperationVersion == 1 && x.AppliedAt == null && x.ExecutionQueueItemId == null && x.ScheduledAt == null
                && !_db.ModelChangeAttempts.Any(a => a.ModelChangeRequestId == x.Id && (a.FinishedAt == null || a.Result == "Applied")))
            .ToListAsync(ct);
        const string changed = "Alguna ficha cambió o no admite reintento local. Actualice la selección. No se inició ningún reintento.";
        if (requests.Count != items.Count) return Error(UseCaseHttpStatus.Conflict, changed);
        foreach (var request in requests)
            if (Convert.ToBase64String(request.RowVersion) != versions[request.PublicId]
                || request.Snapshot is not { EffectiveJson: null } || !LocalModelChangeApplication.Intact(request)
                || !await ModelChangeApprovalGate.IsSatisfiedAsync(_db, request, ct))
                return Error(UseCaseHttpStatus.Conflict, changed);
        return UseCaseResponse.Ok(new { Count = requests.Count });
    }

    public async Task<UseCaseResponse> RetryApplicationAsync(Guid taskId, RetryModelApplicationRequest input, CancellationToken cancellationToken)
    {
        var actor = await ResolveCurrentApproverAsync(cancellationToken);
        if (!CanRetryLocal(actor) || actor.SysUserId is not long userId)
            return UseCaseResponse.Forbidden("Para reintentar se requiere consultar, despachar y reintentar el despacho.");
        var request = await _db.ModelChangeRequests.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == taskId, cancellationToken);
        if (request is null) return Error(UseCaseHttpStatus.NotFound, "No se encontró la solicitud.");
        if (request.Status is not (ModelChangeRequestStatuses.Accepted or ModelChangeRequestStatuses.Failed)
            || request.ExecutionQueueItemId.HasValue || request.AppliedAt.HasValue
            || Convert.ToBase64String(request.RowVersion) != input.RowVersion)
            return Error(UseCaseHttpStatus.Conflict, "La solicitud cambió o ya no admite reintentos. Actualice la ficha.");
        string? reason;
        try
        {
            reason = OperationReasonRules.NormalizeAndValidate(input.OperationReason,
                await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, cancellationToken));
        }
        catch (ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
        request = await ApplyLocalAsync(request, userId, true, reason, cancellationToken);
        return UseCaseResponse.Ok(await LocalDetailAsync(request, cancellationToken));
    }

    internal async Task<UseCaseResponse> FinishLocalDeletionAsync(UseCaseResponse result, CancellationToken ct)
    {
        if (result.Value is not AccessChangeTaskDto { ApplicationStatus: ModelChangeRequestStatuses.Accepted } task)
            return result;
        var request = await _db.ModelChangeRequests.AsNoTracking().SingleAsync(x => x.PublicId == task.Id, ct);
        var applied = await ApplyLocalAsync(request, request.RequestedBySysUserId, false, null, ct);
        return UseCaseResponse.Ok(await LocalDetailAsync(applied, ct));
    }

    private Task<ModelChangeRequest> ApplyLocalAsync(ModelChangeRequest request, long actorId, bool retry, string? reason, CancellationToken ct)
    {
        if (_audit is null) throw new InvalidOperationException("No se pudo iniciar la auditoría de la aplicación.");
        GovernancePolicyModelService Policies()
        {
            var access = new AccessGovernancePolicyService(_db, audit: _audit, executionQueue: _executionQueue);
            return new GovernancePolicyModelService(_db, this, access, access, _audit);
        }
        var deletion = request.OperationType == ExecutionOperationTypes.Delete;
        using var payload = System.Text.Json.JsonDocument.Parse(request.PayloadJson);
        var variant = payload.RootElement.GetProperty("operationVariant").GetString();
        Func<ModelChangeRequest, CancellationToken, Task<string>> apply = request.EntityType switch
        {
            _ when variant == LocalDescriptiveModelChange.Variant =>
                (value, token) => LocalDescriptiveModelChange.ApplyAsync(_db, _audit, value, token),
            _ when variant == TechnicalAccessModelService.LocalOperationsVariant =>
                new TechnicalAccessModelService(_db, new TechnicalAccessCatalogService(_db), _audit, this,
                    new SATAxis.Infrastructure.Batch.AccessImpactPopulationQuery(_db)).ApplyLocalLimitsAsync,
            _ when variant == AgileEnterpriseService.LocalStructureProfileVariant =>
                new AgileEnterpriseService(_db, this, _audit).ApplyLocalStructureProfileAsync,
            nameof(ActionGovernancePolicy) or nameof(AccessGovernancePolicy) => Policies().ApplyLocalPolicyAsync,
            nameof(SysGroup) when deletion => new SysSecurityCatalogService(
                new EfApplicationDataSession(_db), _audit, this).ApplyLocalSysGroupDeletionAsync,
            nameof(SysRole) when deletion => new SysSecurityCatalogService(
                new EfApplicationDataSession(_db), _audit, this).ApplyLocalSysRoleDeletionAsync,
            nameof(SysUser) when deletion => new SysUserSecurityAssignmentService(new EfApplicationDataSession(_db), _audit,
                new SATAxis.Infrastructure.Auth.Pbkdf2PasswordHasher(), _currentSysUser, this).ApplyLocalSysUserDeletionAsync,
            nameof(ReportDefinition) when deletion => new ReportService(_db, tasks: this, audit: _audit,
                currentSysUser: _currentSysUser, queue: _executionQueue).ApplyLocalReportDefinitionDeletionAsync,
            nameof(ScheduledJob) when deletion => new ScheduledJobService(_db, _executionQueue ?? new ExecutionQueueService(_db),
                this, _audit).ApplyLocalScheduledJobDeletionAsync,
            nameof(MatrixGroup) when deletion => new MatrixGroupManagementService(_db, this, _audit).ApplyLocalMatrixGroupDeletionAsync,
            nameof(MatrixTemplate) when deletion => new MatrixTemplateApplicationService(_db, new MatrixPublicBoundaryService(_db),
                this, _audit).ApplyLocalMatrixTemplateDeletionAsync,
            nameof(SoDRule) when deletion => new SoDRuleLifecycleService(_db, this, _audit).ApplyLocalSoDRuleDeletionAsync,
            nameof(OrganizationUnitType) when deletion => new FormalOrganizationLifecycleService(_db, _audit,
                new RelationshipPublicBoundaryService(_db), this).ApplyLocalOrganizationUnitTypeDeletionAsync,
            nameof(BusinessProcess) when deletion => new FormalOrganizationLifecycleService(_db, _audit,
                new RelationshipPublicBoundaryService(_db), this).ApplyLocalBusinessProcessDeletionAsync,
            nameof(CostCenter) when deletion => new FormalOrganizationLifecycleService(_db, _audit,
                new RelationshipPublicBoundaryService(_db), this).ApplyLocalCostCenterDeletionAsync,
            nameof(SecurityMatrix) when deletion => new SecurityMatrixService(_db, _currentSysUser, _audit,
                new MatrixPublicBoundaryService(_db), this).ApplyLocalSecurityMatrixDeletionAsync,
            nameof(TechnicalPlatform) when deletion => new TechnicalCatalogLifecycleService(_db, _audit, this,
                new SATAxis.Infrastructure.Batch.AccessImpactPopulationQuery(_db)).ApplyLocalTechnicalPlatformDeletionAsync,
            nameof(BusinessApplicationConnector) when deletion => new TechnicalCatalogLifecycleService(_db, _audit, this,
                new SATAxis.Infrastructure.Batch.AccessImpactPopulationQuery(_db)).ApplyLocalApplicationConnectorDeletionAsync,
            nameof(CertificationCampaign) when deletion => (value, token) =>
                CertificationCampaignApplicationService.ApplyLocalCampaignDeletionAsync(_db, _audit, value, token),
            _ when deletion => throw new InvalidOperationException("La baja no tiene un aplicador local compatible."),
            nameof(SysGroup) or nameof(SysRole) => new SysSecurityCatalogService(
                new EfApplicationDataSession(_db), _audit, this).ApplyDefinitionAsync,
            nameof(ReportDefinition) => new ReportService(_db, tasks: this, audit: _audit,
                currentSysUser: _currentSysUser, queue: _executionQueue).ApplyLocalDefinitionAsync,
            nameof(ScheduledJob) => new ScheduledJobService(_db, _executionQueue ?? new ExecutionQueueService(_db),
                this, _audit).ApplyLocalDefinitionAsync,
            nameof(SysUser) => new SysUserSecurityAssignmentService(new EfApplicationDataSession(_db), _audit,
                new SATAxis.Infrastructure.Auth.Pbkdf2PasswordHasher(), _currentSysUser, this).ApplyLocalDefinitionAsync,
            nameof(MatrixGroup) => new MatrixGroupManagementService(_db, this, _audit).ApplyLocalDefinitionAsync,
            nameof(MatrixTemplate) => new MatrixTemplateApplicationService(_db, new MatrixPublicBoundaryService(_db),
                this, _audit).ApplyLocalDefinitionAsync,
            nameof(SecurityMatrix) => new SecurityMatrixService(_db, _currentSysUser, _audit,
                new MatrixPublicBoundaryService(_db), this).ApplyLocalDefinitionAsync,
            nameof(SoDRule) => new SoDRuleLifecycleService(_db, this, _audit).ApplyLocalDefinitionAsync,
            nameof(Company) => new CompanyModelService(_db, new CrudService<Company>(_db, _audit),
                this, _audit, _companyValidator).ApplyLocalDefinitionAsync,
            nameof(CostCenter) => new CostCenterApplicationService(_db, new RelationshipPublicBoundaryService(_db),
                new FormalOrganizationLifecycleService(_db, _audit, new RelationshipPublicBoundaryService(_db), this),
                _audit, this).ApplyLocalDefinitionAsync,
            nameof(CertificationCampaign) => new CertificationWorkbenchApplicationService(new EfApplicationDataSession(_db),
                new AgileGovernanceStore(_db), _executionQueue ?? new ExecutionQueueService(_db),
                new CertificationScopeResolver(_db, new EnterpriseLookupService(_db)), new EffectiveAccessCalculationService(_db),
                _currentSysUser, _audit, tasks: this).ApplyDraftAsync,
            nameof(Connector) => new ConnectorOperationConfigurationService(_db, _audit, this).ApplyLocalOperationsAsync,
            nameof(BusinessApplication) => new BusinessApplicationManagementService(_db, _audit, this).ApplyLocalApplicationAsync,
            nameof(AccessDeviation) => (value, token) => ManualBusinessActionService.ApplyLocalDecisionAsync(_db, _audit, value, token),
            nameof(Person) => ApplyLocalPersonProfileAsync,
            nameof(Account) => new AccountDiscovery.MainAccountService(_db, this, _audit).ApplyLocalSelectionAsync,
            nameof(OrganizationUnit) => new OrganizationTreeAdministrationService(_db,
                new FormalOrganizationLifecycleService(_db, _audit, new RelationshipPublicBoundaryService(_db), this),
                this, _audit).ApplyLocalProfileAsync,
            nameof(TechnicalPlatform) => new TechnicalPlatformModelService(_db, new CrudService<TechnicalPlatform>(_db, _audit),
                new AccessCatalogPublicBoundaryService(_db), this, _audit).ApplyLocalDefinitionAsync,
            nameof(BusinessProcess) => new BusinessProcessModelService(_db, new CrudService<BusinessProcess>(_db, _audit),
                new RelationshipPublicBoundaryService(_db), this, _audit).ApplyLocalDefinitionAsync,
            nameof(OrganizationUnitType) => new OrganizationUnitTypeModelService(_db, new CrudService<OrganizationUnitType>(_db, _audit),
                new RelationshipPublicBoundaryService(_db), this, _audit).ApplyLocalDefinitionAsync,
            _ => throw new InvalidOperationException("La solicitud no tiene un aplicador local compatible.")
        };
        return LocalModelChangeApplication.ApplyAsync(_db, request.PublicId, request.RowVersion.ToArray(), actorId,
            retry, apply, ct, async (current, token) =>
            {
                if (!retry) return;
                var actor = await ResolveCurrentApproverAsync(token);
                if (actor.SysUserId != actorId || !CanRetryLocal(actor))
                    throw new UnauthorizedAccessException("Ya no tiene permiso para reintentar la aplicación.");
            }, (result, token) => AuditLocalApplicationAsync(result, retry, reason, token));
    }

    internal Task<ModelChangeRequest> ApplyAtSaveAsync(ModelChangeRequest request,
        Func<ModelChangeRequest, CancellationToken, Task<string>> apply, CancellationToken ct)
        => LocalModelChangeApplication.ApplyAsync(_db, request.PublicId, request.RowVersion.ToArray(),
            request.RequestedBySysUserId, false, apply, ct,
            audit: (result, token) => AuditLocalApplicationAsync(result, false, null, token));

    private async Task AuditLocalApplicationAsync(ModelChangeRequest result, bool retry, string? reason, CancellationToken ct)
    {
        var writer = _audit ?? new AuditWriter(_db, _currentSysUser, Microsoft.Extensions.Logging.Abstractions.NullLogger<AuditWriter>.Instance);
        OperationReasonContext context;
        if (retry)
        {
            var actor = _currentSysUser.SysUserPublicId;
            var missing = string.IsNullOrWhiteSpace(reason);
            context = new(missing ? "Absent" : "HumanCaptured", "Human", actor,
                missing ? "None" : "Human", missing ? null : actor, result.PublicId,
                await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, ct) == OperationReasonMode.Required);
        }
        else
        {
            context = OperationReasonContextStorage.ReadReused(result.PayloadJson, result.PublicId)
                ?? throw new InvalidOperationException("La solicitud no conserva la procedencia del motivo.");
            reason = OperationReasonContextStorage.ReadReason(result.PayloadJson);
        }
        var applied = result.AppliedAt.HasValue;
        await writer.WriteOperationReasonAsync(retry ? "RetryApplication" : "ApplyModelChange",
            nameof(ModelChangeRequest), result.PublicId, null, new { result.Status, result.ApprovalStatus },
            reason ?? "", context, ct, module: "Gobierno de cambios", category: "Tareas de cambios",
            result: applied ? "Success" : "Failed",
            message: applied ? "Se aplicó el cambio en la API." : "Falló la aplicación del cambio en la API.");
    }

    private Task<UseCaseResponse> WithdrawLocalAsync(Guid id, string? reason, OperationReasonMode mode, CancellationToken ct)
        => SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            var request = await LocalModelChangeApplication.LockAsync(_db, id, token);
            var actor = await ResolveCurrentApproverAsync(token);
            if (actor.SysUserId is null || !ChangeTaskAuthorization.CanOperate(actor.EffectiveRoles, ChangeTaskAction.Withdraw))
                return UseCaseResponse.Forbidden("No tiene permiso para retirar la propuesta.");
            if (!CanWithdrawLocal(request))
                return Error(UseCaseHttpStatus.Conflict, "La solicitud ya no se puede retirar. Actualice la ficha.");
            if (_audit is null) throw new InvalidOperationException("No se pudo iniciar la auditoría del retiro.");
            request.Status = ModelChangeRequestStatuses.Withdrawn;
            request.Snapshot.ApplicationCheckpointJson = null;
            await _db.SaveChangesAsync(token);
            await _audit.WriteCapturedOperationReasonAsync("Withdraw", nameof(ModelChangeRequest), request.PublicId,
                newValues: new { request.Status, request.ApprovalStatus }, justification: reason ?? "",
                required: mode == OperationReasonMode.Required, cancellationToken: token, module: "Gobierno de cambios",
                category: "Tareas de cambios", message: "Se retiró la propuesta sin aplicar el cambio.");
            return UseCaseResponse.Ok(await LocalDetailAsync(request, token));
        }, ct, IsolationLevel.Serializable);
}
