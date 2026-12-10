using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class BusinessApplicationManagementService
{
    public const string ModelVariant = "BusinessApplicationModel";
    internal const string LocalProfileVariant = "BusinessApplicationProfile";
    internal static readonly string[] ModelOwnerFields = ["functionalOwnerPersonId", "technicalOwnerPersonId"];
    internal static string ConnectorLinksResourceKey(long applicationId) => $"application-connector-links:{applicationId:D20}";
    private static readonly JsonSerializerOptions ModelJson = new(JsonSerializerDefaults.Web);
    private ITechnicalAccessModelService CreateTechnicalModels() => new TechnicalAccessModelService(_db,
        new TechnicalAccessCatalogService(_db), _audit, _tasks!, _population ?? new AccessImpactPopulationQuery(_db));
    private ITechnicalCatalogLifecycleService CreateLifecycle() => new TechnicalCatalogLifecycleService(_db, _audit,
        _tasks!, _population ?? new AccessImpactPopulationQuery(_db), technicalModels: CreateTechnicalModels());

    private async Task<BusinessApplication> CreateModelAsync(SaveBusinessApplicationRequest request, CancellationToken ct)
        => (await SaveDefinitionModelAsync(null, new(request, null, [], [], request.OperationReason), CreateTechnicalModels(), CreateLifecycle(), ct)).Application;

    internal async Task<BusinessApplicationDefinitionSaveResult> SaveDefinitionModelAsync(Guid? id, SaveBusinessApplicationDefinitionRequest request,
        ITechnicalAccessModelService models, ITechnicalCatalogLifecycleService lifecycle, CancellationToken cancellationToken)
    {
        var submissionKey = _db.Database.CurrentTransaction is null ? LocalModelChangeCatalog.SubmissionKey(_tasks) : null;
        var result = await PrepareDefinitionModelAsync(id, request, models, lifecycle, submissionKey, cancellationToken);
        if (result.GovernedTask is not { } local) return result;
        if (local.ApplicationStatus == ModelChangeRequestStatuses.Accepted)
            local = await GovernedCatalogCommand.ApplyAcceptedAsync(_db, _tasks!, local, ApplyLocalApplicationAsync, cancellationToken);
        var effective = await GetAsync(result.Application.PublicId, cancellationToken)
            ?? throw new InvalidOperationException("No se pudo recuperar la Aplicación guardada.");
        var pending = local.ApplicationStatus != ModelChangeRequestStatuses.Applied;
        if (pending)
        {
            effective.ModelChangeTaskId = local.Id;
            effective.ModelChangeStatus = local.ApplicationStatus;
        }
        return new(effective, pending ? 1 : 0) { GovernedTask = local };
    }

    private Task<BusinessApplicationDefinitionSaveResult> PrepareDefinitionModelAsync(Guid? id, SaveBusinessApplicationDefinitionRequest request,
        ITechnicalAccessModelService models, ITechnicalCatalogLifecycleService lifecycle, Guid? submissionKey, CancellationToken cancellationToken)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var (current, before, normalized, creation, scopes, approvalTargets, technicalEdits, technicalGrants) =
                await PrepareDefinitionAsync(id, request, models, lifecycle, ct);
            if (scopes.Count == 0) return new BusinessApplicationDefinitionSaveResult(current, 0);
            var requiredPermissions = await RequireApplicationScopesAsync(scopes, technicalGrants, ct);
            var reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(_db, scopes, false, ct);
            var applicationId = current.PublicId;
            normalized = normalized with
            {
                Reason = OperationReasonRules.NormalizeAndValidate(normalized.Reason, reasonRequirements.EffectiveMode),
                Permissions = normalized.Permissions.Select(change => change.Definition is { } permission
                    ? change with { Definition = permission with { BusinessApplicationId = applicationId } } : change).ToArray(),
                Roles = normalized.Roles.Select(change => change.Definition is { } role
                    ? change with { Definition = role with { BusinessApplicationId = applicationId } } : change).ToArray()
            };
            var attributeIntent = !creation && IsApplicationAttributesOnly(scopes)
                ? ApplicationProfileIntent(before.Profile, normalized.Application, normalized.RequestedProperties?.ToArray()) : null;
            var canApplyLocally = submissionKey.HasValue && !creation && scopes.All(IsLocalDefinitionScope)
                && (!scopes.Contains(new ModelChangePolicyScope(nameof(BusinessApplication), ExecutionOperationTypes.UpdateAttributes))
                    || IsLocalProfile(ApplicationProfileIntent(before.Profile, normalized.Application)))
                && technicalEdits.All(x => LocalDescriptiveModelChange.Matches(x.EntityType, x.Intent))
                && !await HasTemplateDependencyAsync(before, normalized, technicalEdits, approvalTargets, ct);
            if (canApplyLocally && submissionKey is Guid key && IsLocalProfile(attributeIntent)
                && normalized.Permissions.Count == 0 && normalized.Roles.Count == 0
                && normalized.ConnectorConfigurations is not { Count: > 0 })
            {
                var service = (AccessChangeTaskApplicationService)_tasks!;
                var after = BusinessApplicationProfileDefinition.From(normalized.Application) with { ConnectorIds = before.Profile.ConnectorIds };
                var local = await service.RegisterLocalAsync(current, new(nameof(BusinessApplication), current.Id,
                    ExecutionQueueTypes.OperationalCatalogLifecycle, ExecutionOperationTypes.UpdateAttributes,
                    $"Actualizar perfil de la Aplicación '{normalized.Application.Name}'", normalized.Reason,
                    JsonSerializer.Serialize(before.Profile, ModelJson), JsonSerializer.Serialize(after, ModelJson), [],
                    OperationVariant: LocalProfileVariant, UpdateIntent: attributeIntent,
                    BaseRowVersion: Convert.ToBase64String(current.RowVersion)), key, ct);
                await _audit.WriteCapturedChangeAsync("RequestBusinessApplicationDefinition", nameof(BusinessApplication),
                    current.PublicId, before.Profile, after, context: new { TaskId = local.PublicId },
                    justification: normalized.Reason ?? "", required: reasonRequirements.EffectiveMode == OperationReasonMode.Required,
                    cancellationToken: ct);
                return new BusinessApplicationDefinitionSaveResult(current, 1) { GovernedTask = await service.LocalDetailAsync(local, ct) };
            }
            if (canApplyLocally && submissionKey is Guid aggregateKey)
            {
                await RequireLocalConnectorChangesAsync(current, before, normalized, ct);
                return await RegisterLocalDefinitionAsync(current, before, normalized, scopes, approvalTargets,
                    technicalEdits, requiredPermissions, aggregateKey, reasonRequirements.EffectiveMode == OperationReasonMode.Required, ct);
            }

            if (!creation)
                await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(BusinessApplication), current.Id, ct, attributeIntent);
            await ModelChangeAdmissionGuard.RequireApplicationAsync(_db, current.Id, DefinitionSnapshot(before, normalized), ct, attributeIntent);
            var immediate = true;
            foreach (var scope in scopes)
                immediate &= (await ActionGovernancePolicyResolver.ResolveAsync(_db, scope.EntityType, scope.OperationType, ct)).ExecutionMode == ActionExecutionModes.Immediate;
            if (immediate && (!submissionKey.HasValue || creation || !scopes.All(IsLocalDefinitionScope))
                && !scopes.Any(x => x.EntityType is nameof(TechnicalRole) or nameof(TechnicalPermission)
                || x.OperationType is ExecutionOperationTypes.Activate or ExecutionOperationTypes.Deactivate))
            {
                var noticeDestinations = scopes.Any(x => x.EntityType is nameof(TechnicalRole) or nameof(TechnicalPermission)
                    || x.OperationType is ExecutionOperationTypes.UpdateConnectors or ExecutionOperationTypes.UpdateExternalIdentifier);
                var noticeBefore = creation ? null : await CatalogResponsibilityNotice.ReadApplicationAsync(_db, current, noticeDestinations, ct);
                using var authority = new BusinessApplicationDefinitionExecution(_db, current.PublicId, true,
                    requestedProperties: normalized.RequestedProperties, creating: creation,
                    capturedReason: normalized.Reason ?? string.Empty,
                    capturedReasonRequired: reasonRequirements.EffectiveMode == OperationReasonMode.Required);
                var applied = await new BusinessApplicationDefinitionService(_db, this, models, lifecycle).SaveAsync(current.PublicId, normalized, ct);
                await _audit.WriteCapturedOperationReasonAsync("SaveBusinessApplicationDefinition", nameof(BusinessApplication), current.PublicId,
                    before, applied.Application, normalized.Reason ?? string.Empty,
                    reasonRequirements.EffectiveMode == OperationReasonMode.Required, ct);
                var appliedAggregate = await ReadAggregateAsync(applied.Application, models, ct);
                await FormalCatalogNotice.CaptureAsync(_db, applied.Application, scopes.Select(x => x.OperationType), [], ct,
                    contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, noticeBefore,
                        await CatalogResponsibilityNotice.ReadApplicationAsync(_db, applied.Application, noticeDestinations, ct), ct),
                    beforeValues: creation ? null : new ModelEnvelope(before, null), afterValues: new ModelEnvelope(appliedAggregate, null),
                    noticeActions: scopes);
                return applied;
            }
            var tasks = _tasks ?? throw new InvalidOperationException("No está disponible el servicio de gobierno de Aplicaciones.");
            var people = await ReadDefinitionPopulationAsync(current, normalized, ct);
            var metadata = new ModelMetadata(scopes.ToArray(), await ReadDependenciesAsync(normalized, ct),
                normalized.RequestedProperties?.ToArray(), ApplicationDefinitionCommandMetadata.From(normalized));
            var prepared = await tasks.PrepareEntityAsync(new(nameof(BusinessApplication), current.Id, ExecutionQueueTypes.AccessModelReconciliation,
                scopes[0].OperationType, $"Guardar definición de la Aplicación '{normalized.Application.Name}'",
                normalized.Reason, creation ? "{}" : JsonSerializer.Serialize(new ModelEnvelope(before, null), ModelJson),
                DefinitionSnapshot(before, normalized), people, OperationVariant: ModelVariant,
                ModelDefinitionJson: JsonSerializer.Serialize(metadata, ModelJson), BaseRowVersion: creation ? null : normalized.RowVersion,
                OperationTypes: scopes.Select(x => x.OperationType).Distinct().ToArray(), GovernanceEntityType: scopes[0].EntityType,
                PolicyScopes: scopes, RequiredResourcePermissionKeys: requiredPermissions,
                UpdateIntent: attributeIntent,
                ApprovalTargetScopes: approvalTargets,
                Resources: [new(ConnectorLinksResourceKey(current.Id), "la definición completa de la Aplicación")]), ct);
            var task = GovernedCatalogCommand.RequireTask(prepared, "No se pudo registrar la definición completa de la Aplicación.");
            var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
            await GovernedCommandApplicationCheckpoint.CaptureAsync<BusinessApplication>(_db, taskId, current.Id, ct);
            var auditBefore = new ModelEnvelope(before, null);
            var auditAfter = new ModelEnvelope(before, BusinessApplicationDefinition.From(normalized));
            await _audit.WriteCapturedChangeAsync("RequestBusinessApplicationDefinition", nameof(BusinessApplication), current.PublicId,
                auditBefore, auditAfter, context: new { TaskId = task.Id, Scopes = scopes },
                justification: normalized.Reason ?? string.Empty,
                required: reasonRequirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct,
                message: "Se registró la definición completa; ningún cambio del modelo se aplica antes de completar todas las aprobaciones.");
            var effective = (await GetAsync(current.PublicId, ct))!; effective.ModelChangeTaskId = task.Id;
            effective.ModelChangeStatus = task.WorkerDispatch?.Status ?? task.Snapshot?.Status;
            return new BusinessApplicationDefinitionSaveResult(effective, 1);
        }, cancellationToken, IsolationLevel.Serializable);

    private async Task<PreparedApplicationDefinition> PrepareDefinitionAsync(Guid? id, SaveBusinessApplicationDefinitionRequest request,
        ITechnicalAccessModelService models, ITechnicalCatalogLifecycleService lifecycle, CancellationToken ct)
    {
        var current = id.HasValue ? await GetAsync(id.Value, ct) ?? throw new InvalidOperationException("No se encontró la Aplicación.") : null;
        if (current is not null)
        {
            UpdateVersion.RequireMatch(request.RowVersion, current.RowVersion);
        }
        var oldConnectors = current is null ? [] : (await GetConnectorsAsync(current.PublicId, ct))!.Select(x => x.ConnectorId).ToArray();
        var normalized = NormalizeDefinition(request, current, oldConnectors);
        normalized = await NormalizeConnectorConfigurationsAsync(normalized, ct);
        await ValidateModelProfileAsync(normalized.Application, current, ct);
        var creation = current is null || current.CreationPending;
        if (current is null)
        {
            current = new BusinessApplication { Code = normalized.Application.Code, Name = normalized.Application.Name,
                Status = "Inactive", CreationPending = true };
            _db.Add(current); await _db.SaveChangesAsync(ct);
            normalized = normalized with { RowVersion = Convert.ToBase64String(current.RowVersion), OriginalConnectorIds = [] };
            current = (await GetAsync(current.PublicId, ct))!;
        }
        var before = await ReadAggregateAsync(current, models, ct);
        await RequireStableApplicationCodeAsync(current, normalized.Application.Code, ct, normalized);
        var approvalTargets = new List<ModelApprovalTargetScope>();
        var technicalEdits = new List<TechnicalProfileEdit>();
        var technicalGrants = new HashSet<string>(StringComparer.Ordinal);
        var scopes = await DescribeModelAsync(current, before, normalized, models, lifecycle, creation, ct, approvalTargets,
            technicalEdits: technicalEdits, technicalGrants: technicalGrants);
        if (!creation)
            await BusinessApplicationPendingChanges.RequireAvailableAsync(_db, current.Id, ct,
                IsApplicationAttributesOnly(scopes) ? ApplicationProfileIntent(before.Profile, normalized.Application, normalized.RequestedProperties?.ToArray()) : null);
        return new(current, before, normalized, creation, scopes, approvalTargets.ToArray(), technicalEdits.ToArray(), technicalGrants);
    }

    private static bool IsApplicationAttributesOnly(IReadOnlyList<ModelChangePolicyScope> scopes) => scopes is
        [{ EntityType: nameof(BusinessApplication), OperationType: ExecutionOperationTypes.UpdateAttributes }];

    internal static bool IsLocalProfile(UpdateIntent? intent) => intent is { ChangedProperties.Count: > 0 }
        && intent.ChangedProperties.All(property => property is "code" or "name" or "description" or "businessProcessIds"
            or "functionalOwnerPersonId" or "technicalOwnerPersonId" or "criticality" or "certificationFrequency");

    internal async Task<string> ApplyLocalProfileAsync(ModelChangeRequest request, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(request.PayloadJson);
        var root = payload.RootElement;
        var intent = root.GetProperty("updateIntent").Deserialize<UpdateIntent>();
        if (request.EntityType != nameof(BusinessApplication) || root.GetProperty("operationVariant").GetString() != LocalProfileVariant
            || !IsLocalProfile(intent))
            throw new InvalidOperationException("La solicitud no corresponde a un perfil local de Aplicación.");
        var change = ModelDefinitionApplication.FromRequest(request);
        change.RequireOperations(root, [ExecutionOperationTypes.UpdateAttributes]);
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
        var applicationId = await _db.BusinessApplications.Where(x => x.Id == request.EntityId && !x.IsDeleted && !x.CreationPending)
            .Select(x => x.PublicId).SingleAsync(ct);
        var current = await GetAsync(applicationId, ct) ?? throw new InvalidOperationException("La Aplicación ya no está disponible.");
        if (current.DeletionPending) throw new InvalidOperationException("La Aplicación tiene una eliminación pendiente.");
        var before = ReadLocalProfile(current);
        var original = JsonSerializer.Deserialize<BusinessApplicationProfileDefinition>(change.BeforeJson, ModelJson)
            ?? throw new InvalidOperationException("La solicitud no conserva el perfil original.");
        var proposed = JsonSerializer.Deserialize<BusinessApplicationProfileDefinition>(change.AfterJson, ModelJson)
            ?? throw new InvalidOperationException("La solicitud no conserva el perfil aprobado.");
        if (ModelFieldDelta.Enabled(root) && !IndependentResponsibilityChange.AreIndependent(intent!.ChangedProperties,
                GovernedProfileUpdateIntent.Describe(original, before, null).ChangedProperties, ModelOwnerFields))
            proposed = ModelFieldDelta.MergeProfile(change.BeforeJson, proposed, before, intent!, ModelJson, request.EntityType);
        else if (IndependentResponsibilityChange.AreIndependent(intent!.ChangedProperties,
            GovernedProfileUpdateIntent.Describe(original, before, null).ChangedProperties, ModelOwnerFields))
        {
            proposed = intent.ChangedProperties.All(ModelOwnerFields.Contains)
                ? before with
                {
                    FunctionalOwnerPersonId = intent.ChangedProperties.Contains("functionalOwnerPersonId")
                        ? proposed.FunctionalOwnerPersonId : before.FunctionalOwnerPersonId,
                    TechnicalOwnerPersonId = intent.ChangedProperties.Contains("technicalOwnerPersonId")
                        ? proposed.TechnicalOwnerPersonId : before.TechnicalOwnerPersonId
                }
                : proposed with
                {
                    FunctionalOwnerPersonId = before.FunctionalOwnerPersonId,
                    TechnicalOwnerPersonId = before.TechnicalOwnerPersonId
                };
        }
        else
        {
            change.RequireVersion(current.RowVersion);
            GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(before, ModelJson), change.BeforeJson);
        }
        GovernedModelUpdateIntent.RequireChangedProperties(intent!,
            GovernedProfileUpdateIntent.Describe(before, proposed, intent!.RequestedProperties).ChangedProperties);
        await RequireStableApplicationCodeAsync(current, proposed.Code, ct);
        if (intent.ChangedProperties.Any(x => x is "name" or "description"))
        {
            var connectorIds = (await GetConnectorsAsync(applicationId, ct))!.Select(x => x.ConnectorId).ToArray();
            if (await HasTemplateDependencyAsync(before, proposed.ToRequest(), connectorIds, [], [], ct))
                throw new ResourceVersionConflictException("Una plantilla técnica usa el nombre aprobado. Revise el destino antes de registrar el cambio.");
        }
        var noticeBefore = await CatalogResponsibilityNotice.ReadApplicationAsync(_db, current, false, ct);
        using var authority = new BusinessApplicationDefinitionExecution(_db, current.PublicId, true,
            requestedProperties: intent.RequestedProperties, operationReason: change.OperationReason);
        var saved = await UpdateAsync(applicationId, proposed.ToUpdateRequest(current.RowVersion), ct)
            ?? throw new InvalidOperationException("No se pudo recuperar la Aplicación guardada.");
        var effective = ReadLocalProfile(saved);
        await FormalCatalogNotice.CaptureAsync(_db, saved, [request.OperationType], [], ct,
            contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, noticeBefore,
                await CatalogResponsibilityNotice.ReadApplicationAsync(_db, saved, false, ct), ct),
            beforeValues: before, request: request, afterValues: effective);
        return JsonSerializer.Serialize(effective, ModelJson);
    }

    private static BusinessApplicationProfileDefinition ReadLocalProfile(BusinessApplication application)
        => BusinessApplicationProfileDefinition.From(PutBusinessApplicationRequest.From(application).Normalize().ToSaveRequest());

    private static UpdateIntent ApplicationProfileIntent(BusinessApplicationProfileDefinition before, SaveBusinessApplicationRequest after,
        string[]? requestedProperties = null) =>
        GovernedProfileUpdateIntent.Describe(before, BusinessApplicationProfileDefinition.From(after) with { ConnectorIds = before.ConnectorIds }, requestedProperties);

    private static string DefinitionSnapshot(AggregateState before, SaveBusinessApplicationDefinitionRequest normalized) =>
        JsonSerializer.Serialize(new ModelEnvelope(before, BusinessApplicationDefinition.From(normalized)), ModelJson);

    private sealed record PreparedApplicationDefinition(BusinessApplication Current, AggregateState Before,
        SaveBusinessApplicationDefinitionRequest Normalized, bool Creation, IReadOnlyList<ModelChangePolicyScope> Scopes,
        ModelApprovalTargetScope[] ApprovalTargets, TechnicalProfileEdit[] TechnicalEdits, IReadOnlyCollection<string> TechnicalGrants);

    internal Task<ApprovalPreviewDto> PreviewDefinitionApprovalsAsync(Guid? id, SaveBusinessApplicationDefinitionRequest request,
        ITechnicalAccessModelService models, ITechnicalCatalogLifecycleService lifecycle, Guid requester, CancellationToken cancellationToken)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var requesterId = await ApprovalPreviewPresentation.RequireRequesterAsync(_db, requester, ct);
            var transaction = _db.Database.CurrentTransaction
                ?? throw new InvalidOperationException("La vista previa de la Aplicación requiere una transacción relacional.");
            const string savepoint = "PreviewApplicationApprovals";
            await transaction.CreateSavepointAsync(savepoint, ct);
            try
            {
                var (current, before, normalized, _, scopes, targets, _, technicalGrants) = await PrepareDefinitionAsync(id, request, models, lifecycle, ct);
                await RequireApplicationScopesAsync(scopes, technicalGrants, ct);
                var snapshot = new ExecutionQueueItem
                {
                    EntityType = nameof(BusinessApplication), EntityId = current.Id, JobType = ExecutionQueueTypes.AccessModelReconciliation,
                    RequestedBySysUserId = requesterId,
                    PayloadJson = JsonSerializer.Serialize(new
                    {
                        operationVariant = ModelVariant,
                        afterJson = DefinitionSnapshot(before, normalized),
                        approvalTargetScopes = targets
                    }, ModelJson)
                };
                return await new ModelApprovalPreview(_db).ReadAsync(snapshot, scopes, ct);
            }
            finally
            {
                await transaction.RollbackToSavepointAsync(savepoint, CancellationToken.None);
                _db.ChangeTracker.Clear();
                await transaction.ReleaseSavepointAsync(savepoint, CancellationToken.None);
            }
        }, cancellationToken, IsolationLevel.Serializable);

    private async Task<BusinessApplicationConnectorResponse?> AssignConnectorModelAsync(Guid id, SaveBusinessApplicationConnectorRequest request, CancellationToken ct)
    {
        var current = await GetAsync(id, ct); if (current is null) return null;
        var connectors = (await GetConnectorsAsync(id, ct))!.Select(x => x.ConnectorId).ToArray();
        if (connectors.Contains(request.ConnectorId)) throw new InvalidOperationException("El Conector ya está asociado con la Aplicación.");
        var result = await SaveDefinitionModelAsync(id, new(PutBusinessApplicationRequest.From(current).ToSaveRequest()
            with { ConnectorIds = [.. connectors, request.ConnectorId] }, Convert.ToBase64String(current.RowVersion), [], [], request.OperationReason, connectors),
            CreateTechnicalModels(), CreateLifecycle(), ct);
        return await GetConnectorResponseAsync(current.Id, (await _db.Connectors.Where(x => x.PublicId == request.ConnectorId).Select(x => x.Id).SingleAsync(ct)), ct)
            ?? new(request.ConnectorId, id, request.ConnectorId, false, null) { ModelChangeTaskId = result.Application.ModelChangeTaskId,
                RowVersion = result.Application.RowVersion, ModelChangeStatus = result.Application.ModelChangeStatus };
    }

    private async Task ConfigureConnectorModelAsync(Guid id, ApplicationConnectorConfigurationChange change, CancellationToken ct)
    {
        var current = await GetAsync(id, ct) ?? throw new InvalidOperationException("No se encontró la Aplicación.");
        await SaveDefinitionModelAsync(id, new(PutBusinessApplicationRequest.From(current).ToSaveRequest(), Convert.ToBase64String(current.RowVersion), [], [], null,
            ConnectorConfigurations: [change]), CreateTechnicalModels(), CreateLifecycle(), ct);
    }

    internal Task RequireNoModelPendingAsync(long id, CancellationToken ct)
        => BusinessApplicationPendingChanges.RequireAvailableAsync(_db, id, ct);

    private async Task ValidateModelProfileAsync(SaveBusinessApplicationRequest profile, BusinessApplication? current, CancellationToken ct)
    {
        var put = new PutBusinessApplicationRequest { Code = profile.Code, Name = profile.Name, Description = profile.Description!,
            Criticality = profile.Criticality!, Status = profile.Status!, CertificationFrequency = profile.CertificationFrequency!,
            FunctionalOwnerPersonId = profile.FunctionalOwnerPersonId, TechnicalOwnerPersonId = profile.TechnicalOwnerPersonId,
            BusinessProcessIds = profile.BusinessProcessIds!.ToArray(), RowVersion = new byte[8] };
        Validator.ValidateObject(put, new(put), true);
        _ = await ResolvePersonIdAsync(profile.FunctionalOwnerPersonId, "responsable funcional", ct);
        _ = await ResolvePersonIdAsync(profile.TechnicalOwnerPersonId, "responsable técnico", ct);
        if (await _db.BusinessApplications.IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted && x.Code == profile.Code
            && (current == null || x.Id != current.Id), ct)) throw new InvalidOperationException(DuplicateApplicationCodeMessage);
        var existingProcesses = current?.BusinessProcessPublicIds ?? [];
        if (await _db.BusinessProcesses.AnyAsync(x => profile.BusinessProcessIds!.Contains(x.PublicId)
            && !existingProcesses.Contains(x.PublicId) && !ActiveStatuses.Contains(x.Status), ct))
            throw new InvalidOperationException("No se puede agregar un Proceso de Negocio inactivo a la Aplicación.");
        var processes = await _db.BusinessProcesses.Where(x => profile.BusinessProcessIds!.Contains(x.PublicId) && !x.CreationPending).CountAsync(ct);
        if (processes != profile.BusinessProcessIds!.Count) throw new InvalidOperationException("Algún Proceso de Negocio no existe o conserva un alta pendiente.");
        var connectors = await _db.Connectors.Where(x => profile.ConnectorIds!.Contains(x.PublicId) && !x.TechnicalConnection.IsDeleted
            && x.TechnicalConnection.TechnicalPlatform != null && !x.TechnicalConnection.TechnicalPlatform.IsDeleted && !x.TechnicalConnection.TechnicalPlatform.CreationPending).CountAsync(ct);
        if (connectors != profile.ConnectorIds!.Count) throw new InvalidOperationException("Algún Conector o su destino no está disponible.");
    }

    private async Task<SaveBusinessApplicationDefinitionRequest> NormalizeConnectorConfigurationsAsync(SaveBusinessApplicationDefinitionRequest request, CancellationToken ct)
    {
        if (request.ConnectorConfigurations is null) return request;
        if (request.ConnectorConfigurations.Any(change => change is null)
            || request.ConnectorConfigurations.Select(change => change.ConnectorId).Distinct().Count() != request.ConnectorConfigurations.Count)
            throw new InvalidOperationException("La configuración debe corresponder a Conectores asociados y no repetidos.");
        var changes = new List<ApplicationConnectorConfigurationChange>();
        foreach (var change in request.ConnectorConfigurations)
        {
            var connector = await _db.Connectors.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == change.ConnectorId, ct)
                ?? throw new InvalidOperationException("No se encontró el Conector de la configuración.");
            var mechanism = ConnectorAccessMechanisms.Read(connector)
                .SingleOrDefault(x => x.Kind == "SqlEntitlementTable" && !string.IsNullOrWhiteSpace(x.ApplicationColumn));
            changes.Add(change with { ExternalApplicationIdentifier = SqlTableApplicationIdentifier.Normalize(
                change.ExternalApplicationIdentifier, mechanism?.ApplicationIdentifierType ?? "Text", required: false) });
        }
        return request with { ConnectorConfigurations = changes };
    }

    private static SaveBusinessApplicationDefinitionRequest NormalizeDefinition(SaveBusinessApplicationDefinitionRequest request, BusinessApplication? current, Guid[] connectors)
    {
        if (request.Application is null || request.Permissions is null || request.Roles is null) throw new InvalidOperationException("Debe enviar una definición completa de Aplicación.");
        var a = request.Application;
        var processes = a.BusinessProcessIds?.ToArray() ?? current?.BusinessProcessPublicIds.ToArray() ?? [];
        var selected = a.ConnectorIds?.ToArray() ?? connectors;
        if (processes.Contains(Guid.Empty) || processes.Distinct().Count() != processes.Length || selected.Contains(Guid.Empty) || selected.Distinct().Count() != selected.Length)
            throw new InvalidOperationException("Las selecciones de Procesos y Conectores deben ser válidas y no repetidas.");
        if (request.OriginalConnectorIds is not null && !request.OriginalConnectorIds.Order().SequenceEqual(connectors.Order()))
            throw new ResourceVersionConflictException("Los Conectores de la Aplicación cambiaron. Recargue y revise la selección.");
        return request with { Application = a with { Code = a.Code?.Trim() ?? "", Name = a.Name?.Trim() ?? "", Description = a.Description?.Trim() ?? "",
            Criticality = Default(a.Criticality, "Medium"), Status = Default(a.Status, "Active"), CertificationFrequency = Default(a.CertificationFrequency, "Quarterly"),
            BusinessProcessIds = processes.Order().ToArray(), ConnectorIds = selected.Order().ToArray() }, OriginalConnectorIds = connectors.Order().ToArray() };
    }

    private async Task<IReadOnlyList<ModelChangePolicyScope>> DescribeModelAsync(BusinessApplication current, AggregateState before,
        SaveBusinessApplicationDefinitionRequest request, ITechnicalAccessModelService models, ITechnicalCatalogLifecycleService lifecycle,
        bool creation, CancellationToken ct, List<ModelApprovalTargetScope>? approvalTargets = null, long? originTaskId = null,
        List<TechnicalProfileEdit>? technicalEdits = null, ISet<string>? technicalGrants = null)
    {
        var scopes = new List<ModelChangePolicyScope>();
        var target = ToModelPut(request.Application, current.RowVersion);
        var intent = PartialUpdateContract<PutBusinessApplicationRequest>.Describe(before.Profile.ToUpdateRequest(current.RowVersion).Normalize(), target.Normalize(), ModelJson, request.RequestedProperties);
        if (creation) scopes.Add(new(nameof(BusinessApplication), ExecutionOperationTypes.Create));
        else scopes.AddRange(ModelChangeOperations.ForUpdate(intent, target.Status, "connectorIds")
            .Where(x => x != ExecutionOperationTypes.ChangeTechnicalComposition)
            .Select(x => new ModelChangePolicyScope(nameof(BusinessApplication), x)));
        var wanted = request.Application.ConnectorIds!;
        if (!creation && !wanted.ToHashSet().SetEquals(before.Connectors.Select(x => x.ConnectorId)))
            scopes.Add(new(nameof(BusinessApplication), ExecutionOperationTypes.UpdateConnectors));
        foreach (var config in request.ConnectorConfigurations ?? [])
        {
            var previous = before.Connectors.FirstOrDefault(x => x.ConnectorId == config.ConnectorId);
            if (!creation && previous is not null && previous.ExternalApplicationIdentifier != config.ExternalApplicationIdentifier)
                scopes.Add(new(nameof(BusinessApplication), ExecutionOperationTypes.UpdateExternalIdentifier));
        }
        if (request.Permissions.Count + request.Roles.Count > 0 || (request.ConnectorConfigurations?.Count ?? 0) > 0)
        {
            var transaction = _db.Database.CurrentTransaction ?? throw new InvalidOperationException("El guardado integral requiere una transacción relacional.");
            var savepoint = "ValidateApplicationDefinition";
            await transaction.CreateSavepointAsync(savepoint, ct);
            var baseline = _db.ChangeTracker.Entries<ExecutionQueueItem>().Select(x => x.Entity.Id).ToHashSet();
            try
            {
                using var validation = new BusinessApplicationDefinitionExecution(_db, current.PublicId, false, taskId: originTaskId,
                    requestedProperties: request.RequestedProperties, creating: current.CreationPending);
                // Los trabajos temporales sólo describen el alcance. El Motivo real
                // se valida para ese alcance antes de registrar la solicitud definitiva.
                var validationRequest = string.IsNullOrWhiteSpace(request.Reason)
                    ? request with { Reason = "Validación interna de la definición." } : request;
                await new BusinessApplicationDefinitionService(_db, this, models, lifecycle).SaveAsync(current.PublicId, validationRequest, ct);
                var validationJobs = _db.ChangeTracker.Entries<ExecutionQueueItem>()
                    .Where(x => !baseline.Contains(x.Entity.Id)).Select(x => x.Entity).ToArray();
                foreach (var job in validationJobs)
                {
                    using var payload = JsonDocument.Parse(job.PayloadJson);
                    if (technicalGrants is not null && payload.RootElement.TryGetProperty(ResourcePermissionApprovalGuard.PayloadProperty, out var grantKeys)
                        && grantKeys.ValueKind == JsonValueKind.Array)
                        technicalGrants.UnionWith(grantKeys.Deserialize<string[]>() ?? []);
                    var operations = payload.RootElement.GetProperty("operationTypes").Deserialize<string[]>()!;
                    scopes.AddRange(operations.Select(x => new ModelChangePolicyScope(job.EntityType, x)));
                    if (technicalEdits is not null && job.EntityType is nameof(TechnicalRole) or nameof(TechnicalPermission))
                    {
                        var technicalIntent = payload.RootElement.TryGetProperty("updateIntent", out var value) ? value.Deserialize<UpdateIntent>() : null;
                        technicalEdits.Add(new(job.EntityType, job.EntityId.GetValueOrDefault(), technicalIntent));
                    }
                }
                if (approvalTargets is not null)
                    approvalTargets.AddRange(await new ContextualApproverResolver(_db).CaptureTechnicalTargetsAsync(validationJobs, ct));
            }
            finally
            {
                await transaction.RollbackToSavepointAsync(savepoint, CancellationToken.None);
                _db.ChangeTracker.Clear();
                await transaction.ReleaseSavepointAsync(savepoint, ct);
            }
        }
        return scopes.DistinctBy(x => x.Key).ToArray();
    }

    private async Task<AggregateState> ReadAggregateAsync(BusinessApplication current, ITechnicalAccessModelService models, CancellationToken ct)
    {
        var technical = await models.GetBusinessApplicationModelAsync(current.PublicId, ct);
        var connectors = (await GetConnectorsAsync(current.PublicId, ct))!.OrderBy(x => x.ConnectorId).Select(x => new ConnectorState(x.ConnectorId,
            Convert.ToBase64String(x.ConfigurationRowVersion), x.ExternalApplicationIdentifier)).ToArray();
        return new(BusinessApplicationProfileDefinition.From(PutBusinessApplicationRequest.From(current).Normalize().ToSaveRequest()), connectors,
            technical?.TechnicalPermissions.OrderBy(x => x.Id).Select(x => new AccessDefinitionState<TechnicalPermissionDefinition>(x.Id, x.RowVersion,
                TechnicalPermissionDefinition.From(PutTechnicalPermissionRequest.From(x).ToSaveRequest()))).ToArray() ?? [],
            technical?.TechnicalRoles.OrderBy(x => x.Id).Select(x => new AccessDefinitionState<TechnicalRoleDefinition>(x.Id, x.RowVersion,
                TechnicalRoleDefinition.From(PutTechnicalRoleRequest.From(x).ToSaveRequest()))).ToArray() ?? []);
    }

    private async Task<DependencyVersion[]> ReadDependenciesAsync(SaveBusinessApplicationDefinitionRequest request, CancellationToken ct)
    {
        var result = new List<DependencyVersion>();
        var people = new[] { request.Application.TechnicalOwnerPersonId, request.Application.FunctionalOwnerPersonId }.Where(x => x.HasValue).Select(x => x!.Value).ToArray();
        result.AddRange(await _db.Persons.Where(x => people.Contains(x.PublicId)).Select(x => new DependencyVersion(nameof(Person), x.PublicId, Convert.ToBase64String(x.RowVersion))).ToArrayAsync(ct));
        result.AddRange(await _db.BusinessProcesses.Where(x => request.Application.BusinessProcessIds!.Contains(x.PublicId)).Select(x => new DependencyVersion(nameof(BusinessProcess), x.PublicId, Convert.ToBase64String(x.RowVersion))).ToArrayAsync(ct));
        var connectors = await _db.Connectors.Include(x => x.TechnicalConnection).ThenInclude(x => x.TechnicalPlatform)
            .Where(x => request.Application.ConnectorIds!.Contains(x.PublicId)).ToArrayAsync(ct);
        foreach (var connector in connectors)
        {
            result.Add(new(nameof(Connector), connector.PublicId, Convert.ToBase64String(connector.RowVersion)));
            result.Add(new(nameof(TechnicalConnection), connector.TechnicalConnection.PublicId, Convert.ToBase64String(connector.TechnicalConnection.RowVersion)));
            result.Add(new(nameof(TechnicalPlatform), connector.TechnicalConnection.TechnicalPlatform!.PublicId, Convert.ToBase64String(connector.TechnicalConnection.TechnicalPlatform.RowVersion)));
        }
        var resourceIds = request.Permissions.Select(x => x.Definition?.TechnicalAccessResourceId).Concat(request.Roles.Select(x => x.Definition?.TechnicalAccessResourceId)).Where(x => x.HasValue).Select(x => x!.Value).ToArray();
        result.AddRange(await _db.TechnicalAccessResources.Where(x => resourceIds.Contains(x.PublicId)).Select(x => new DependencyVersion(nameof(TechnicalAccessResource), x.PublicId, Convert.ToBase64String(x.RowVersion))).ToArrayAsync(ct));
        // Congelar también los contenidos de Roles referenciados que pueden pertenecer a otro agregado.
        var models = CreateTechnicalModels();
        var roleReferences = new Queue<Guid>(request.Roles.SelectMany(x => x.Definition?.RoleRelations ?? []).Select(x => x.ContributingTechnicalRoleId));
        var seenRoles = new HashSet<Guid>();
        var permissionReferences = request.Roles.SelectMany(x => x.Definition?.TechnicalPermissionIds ?? []).ToHashSet();
        while (roleReferences.TryDequeue(out var roleId))
        {
            if (!seenRoles.Add(roleId)) continue;
            var role = await models.GetTechnicalRoleAsync(roleId, ct);
            if (role is null) continue; // Las claves de altas del mismo borrador todavía no tienen fila efectiva.
            var definition = PutTechnicalRoleRequest.From(role);
            result.Add(new("TechnicalRoleDefinition", roleId, ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(JsonSerializer.Serialize(new { Definition = TechnicalRoleDefinition.From(definition.ToSaveRequest()), RowVersion = role.RowVersion }, ModelJson))));
            foreach (var relation in definition.RoleRelations) roleReferences.Enqueue(relation.ContributingTechnicalRoleId);
            permissionReferences.UnionWith(definition.TechnicalPermissionIds);
        }
        foreach (var permissionId in permissionReferences)
        {
            var permission = await models.GetTechnicalPermissionAsync(permissionId, ct);
            if (permission is not null) result.Add(new("TechnicalPermissionDefinition", permissionId,
                ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(JsonSerializer.Serialize(new { Definition = TechnicalPermissionDefinition.From(PutTechnicalPermissionRequest.From(permission).ToSaveRequest()), RowVersion = permission.RowVersion }, ModelJson))));
        }
        return result.Distinct().OrderBy(x => x.Type).ThenBy(x => x.Id).ToArray();
    }

    private static PutBusinessApplicationRequest ToModelPut(SaveBusinessApplicationRequest a, byte[] version) => new()
    {
        Code = a.Code, Name = a.Name, Description = a.Description!, Criticality = a.Criticality!, FunctionalOwnerPersonId = a.FunctionalOwnerPersonId,
        TechnicalOwnerPersonId = a.TechnicalOwnerPersonId, Status = a.Status!, CertificationFrequency = a.CertificationFrequency!,
        BusinessProcessIds = a.BusinessProcessIds!.ToArray(), RowVersion = version
    };
    private sealed record ModelEnvelope(AggregateState Baseline, BusinessApplicationDefinition? Definition);
    private sealed record ConnectorState(Guid ConnectorId, string RowVersion, string ExternalApplicationIdentifier);
    private sealed record AccessDefinitionState<TDefinition>(Guid Id, string RowVersion, TDefinition Definition);
    private sealed record AggregateState(BusinessApplicationProfileDefinition Profile, ConnectorState[] Connectors,
        AccessDefinitionState<TechnicalPermissionDefinition>[] Permissions, AccessDefinitionState<TechnicalRoleDefinition>[] Roles);
    private sealed record DependencyVersion(string Type, Guid Id, string RowVersion);
    private sealed record TechnicalProfileEdit(string EntityType, long EntityId, UpdateIntent? Intent);
    private sealed record ModelMetadata(ModelChangePolicyScope[] Scopes, DependencyVersion[] Dependencies, string[]? RequestedProperties,
        ApplicationDefinitionCommandMetadata Authority, TechnicalProfileEdit[]? LocalTechnicalEdits = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        bool IndependentApplicationDescription = false);
}
