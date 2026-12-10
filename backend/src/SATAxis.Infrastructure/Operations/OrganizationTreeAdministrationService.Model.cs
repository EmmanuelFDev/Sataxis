using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class OrganizationTreeAdministrationService
{
    public const string ModelOperationVariant = "OrganizationUnitModel";
    internal const string LocalProfileVariant = "OrganizationUnitProfile";
    private static readonly JsonSerializerOptions ModelJson = new(JsonSerializerDefaults.Web);
    internal static readonly string[] UnitOwnerFields = ["responsiblePersonId"];
    private static readonly string[] PendingModelStatuses = [ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Scheduled,
        ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Running, ExecutionQueueStatuses.Failed];
    private static readonly string[] UnitModelOperations = [ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes,
        ExecutionOperationTypes.Move, ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate, ExecutionOperationTypes.Delete,
        ExecutionOperationTypes.AddPosition, ExecutionOperationTypes.RemovePosition,
        ExecutionOperationTypes.AddContextualLaborRole, ExecutionOperationTypes.RemoveContextualLaborRole];

    public async Task<UseCaseResponse> PreviewApprovalsAsync(Guid? id, OrganizationTreeNodeCommand command, Guid requester,
        CancellationToken cancellationToken = default)
    {
        var unit = id.HasValue
            ? await _db.OrganizationUnits.AsNoTracking().SingleOrDefaultAsync(row => row.PublicId == id, cancellationToken) : null;
        if (id.HasValue && unit is null) return UseCaseResponse.NotFound("No se encontró la Unidad Organizativa.");
        if (unit is not null)
        {
            UpdateVersion.RequireMatch(command.RowVersion is null ? null : Convert.ToBase64String(command.RowVersion), unit.RowVersion);
        }
        var (validation, resolved) = await ResolveAsync(command, unit?.Id, unit?.OrganizationUnitTypeId, cancellationToken);
        if (validation is not null) return validation;
        var current = unit is null ? null : await ReadUnitModelAsync(unit, cancellationToken);
        var after = await NormalizeUnitModelAsync(command, resolved!, current, cancellationToken);
        if (unit is not null)
            await RequireNoUnitModelPendingAsync(unit.Id, null, cancellationToken,
                current is null ? null : UnitModelIntent(current, after, command.RequestedProperties));
        if (unit is not null && command.Positions is not null)
            await RequirePositionVersionsAsync(unit.Id, command.PositionVersions, cancellationToken);
        await ValidateUnitPositionsAsync(unit?.Id, current, after, cancellationToken);
        var previous = unit is null || unit.CreationPending ? null : current;
        var scopes = UnitPolicyScopes(previous, after);
        await RequireUnitPermissionsAsync(scopes, previous, after, cancellationToken);
        var example = new ExecutionQueueItem
        {
            EntityType = nameof(OrganizationUnit), EntityId = unit?.Id, JobType = ExecutionQueueTypes.AccessModelReconciliation,
            RequestedBySysUserId = await ApprovalPreviewPresentation.RequireRequesterAsync(_db, requester, cancellationToken),
            PayloadJson = JsonSerializer.Serialize(new { afterJson = JsonSerializer.Serialize(after, ModelJson) }, ModelJson)
        };
        return UseCaseResponse.Ok(await new ModelApprovalPreview(_db).ReadAsync(example, scopes, cancellationToken));
    }

    private async Task<UseCaseResponse> SaveModelAsync(Guid? id, OrganizationTreeNodeCommand command, CancellationToken cancellationToken)
    {
        var result = await PrepareModelAsync(id, command, LocalModelChangeCatalog.SubmissionKey(_tasks), cancellationToken);
        if (result.Value is not OrganizationUnitSaveResponse { GovernedTask.ApplicationStatus: ModelChangeRequestStatuses.Accepted } receipt)
            return result;
        var applied = await GovernedCatalogCommand.ApplyAcceptedAsync(_db, _tasks, receipt.GovernedTask,
            ApplyLocalProfileAsync, cancellationToken);
        if (applied.ApplicationStatus != ModelChangeRequestStatuses.Applied)
            return UseCaseResponse.Ok(receipt with { GovernedTask = applied });
        var positions = (await new OrganizationUnitPositionLifecycleService(_db, _audit!, _tasks, null!)
            .GetEditorSnapshotAsync(receipt.Id, cancellationToken)).Value as OrganizationUnitPositionEditorSnapshotResponse;
        return UseCaseResponse.Ok(receipt with { Saved = true, GovernedTask = applied, PositionSnapshot = positions });
    }

    private Task<UseCaseResponse> PrepareModelAsync(Guid? id, OrganizationTreeNodeCommand command, Guid? submissionKey, CancellationToken cancellationToken)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            OrganizationUnit? unit = id.HasValue ? await _db.OrganizationUnits.SingleOrDefaultAsync(x => x.PublicId == id, ct) : null;
            if (id.HasValue && unit is null) return UseCaseResponse.NotFound("No se encontró la Unidad Organizativa.");
            if (unit is not null)
            {
                await _db.Entry(unit).ReloadAsync(ct);
                if (unit.IsDeleted) return UseCaseResponse.NotFound("No se encontró la Unidad Organizativa.");
                if (command.RowVersion is not { Length: 8 }) return UseCaseResponse.BadRequest("Debe indicar la versión leída de la Unidad Organizativa.");
                UpdateVersion.RequireMatch(Convert.ToBase64String(command.RowVersion), unit.RowVersion);
            }
            var (validation, resolved) = await ResolveAsync(command, unit?.Id, unit?.OrganizationUnitTypeId, ct);
            if (validation is not null) return validation;
            var current = unit is null ? null : await ReadUnitModelAsync(unit, ct);
            var after = await NormalizeUnitModelAsync(command, resolved!, current, ct);
            if (unit is not null)
            {
                try { await RequireNoUnitModelPendingAsync(unit.Id, null, ct, current is null ? null : UnitModelIntent(current, after, command.RequestedProperties)); }
                catch (InvalidOperationException error)
                {
                    return new UseCaseResponse(UseCaseHttpStatus.Conflict, new { code = "organization-unit-model-change-pending", message = error.Message });
                }
            }
            if (unit is not null && command.Positions is not null)
                await RequirePositionVersionsAsync(unit.Id, command.PositionVersions, ct);
            await ValidateUnitPositionsAsync(unit?.Id, current, after, ct);
            var draft = unit is null || unit.CreationPending;
            var scopes = UnitPolicyScopes(draft ? null : current, after);
            var requiredPermissions = await RequireUnitPermissionsAsync(scopes, draft ? null : current, after, ct);
            if (scopes.Count == 0) return UseCaseResponse.Ok(new OrganizationUnitSaveResponse(true, "unit", unit!.PublicId, null));
            var reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(_db, scopes, false, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(command.OperationReason, reasonRequirements.EffectiveMode);
            var intent = draft ? null : UnitModelIntent(current!, after, command.RequestedProperties);
            await ModelChangeAdmissionGuard.RequireDefinitionAsync(_db, nameof(OrganizationUnit), unit?.Id ?? 0,
                current, after, ct, intent);
            if (submissionKey is Guid key && unit is not null && IsLocalProfile(intent)
                && scopes.All(scope => scope.EntityType == nameof(OrganizationUnit)
                    && scope.OperationType is ExecutionOperationTypes.UpdateAttributes or ExecutionOperationTypes.Move))
            {
                var tasks = (AccessChangeTaskApplicationService)_tasks;
                var proposal = await tasks.RegisterLocalAsync(unit, new(nameof(OrganizationUnit), unit.Id,
                    ExecutionQueueTypes.FormalOrganizationLifecycle, scopes[0].OperationType,
                    $"Guardar datos de la Unidad Organizativa {after.Name}", reason,
                    JsonSerializer.Serialize(current, ModelJson), JsonSerializer.Serialize(after, ModelJson), [],
                    OperationVariant: LocalProfileVariant, UpdateIntent: intent, BaseRowVersion: Convert.ToBase64String(unit.RowVersion),
                    OperationTypes: scopes.Select(scope => scope.OperationType).ToArray(),
                    ModelDefinitionJson: await UnitModelDependenciesAsync(unit, after, PolicyAccessReconciliationScope.Empty, ct),
                    RequiredResourcePermissionKeys: requiredPermissions), key, ct);
                if (_audit is not null)
                    await _audit.WriteCapturedChangeAsync("RequestOrganizationUnitChange", nameof(OrganizationUnit), unit.PublicId,
                        current, after, context: new { TaskId = proposal.PublicId, Scopes = scopes }, justification: reason ?? "",
                        required: reasonRequirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct);
                return UseCaseResponse.Ok(new OrganizationUnitSaveResponse(false, "unit", unit.PublicId, null,
                    await tasks.LocalDetailAsync(proposal, ct)));
            }
            var people = unit is null ? new Dictionary<long, PolicyAccessReconciliationScope>()
                : await UnitModelScopesAsync(unit.Id, draft ? null : current, after, ct);
            var populationScope = unit is null ? PolicyAccessReconciliationScope.Empty
                : await UnitPotentialScopeAsync(unit.Id, draft ? null : current, after, ct);
            var immediate = true;
            foreach (var scope in scopes)
                immediate &= (await ActionGovernancePolicyResolver.ResolveAsync(_db, scope.EntityType, scope.OperationType, ct)).ExecutionMode == ActionExecutionModes.Immediate;
            if (unit is null)
            {
                unit = new OrganizationUnit { Code = after.Code, Name = after.Name, Description = after.Description,
                    OrganizationUnitTypeId = resolved!.OrganizationUnitTypeId, CompanyId = resolved.CompanyId,
                    ParentOrganizationUnitId = resolved.ParentId, ResponsiblePersonId = resolved.ResponsiblePersonId,
                    Status = "Inactive", CreationPending = true };
                _db.OrganizationUnits.Add(unit); await _db.SaveChangesAsync(ct);
            }
            if (immediate && people.Count == 0)
            {
                var previousResponsibleId = unit.ResponsiblePersonId;
                await ApplyUnitDefinitionAsync(unit, resolved!, after, current, intent, reason,
                    reasonRequirements.EffectiveMode == OperationReasonMode.Required, null, ct);
                if (_audit is not null) await _audit.WriteCapturedChangeAsync("SaveOrganizationUnit",
                    nameof(OrganizationUnit), unit.PublicId, before: draft ? null : current, after,
                    context: new { ReasonRequirements = reasonRequirements },
                    justification: reason ?? string.Empty, required: reasonRequirements.EffectiveMode == OperationReasonMode.Required,
                    cancellationToken: ct, message: "Se guardó la Unidad Organizativa con sus Posiciones y Roles.");
                var positions = (await new OrganizationUnitPositionLifecycleService(_db, _audit!, _tasks, null!).GetEditorSnapshotAsync(unit.PublicId, ct)).Value
                    as OrganizationUnitPositionEditorSnapshotResponse ?? throw new InvalidOperationException("No se pudo confirmar la selección guardada de Posiciones.");
                var confirmed = new OrganizationUnitSaveResponse(true, "unit", unit.PublicId, null, PositionSnapshot: positions);
                await FormalCatalogNotice.CaptureAsync(_db, unit, scopes.Select(scope => scope.OperationType), [], ct,
                    responsibilityChanged: !draft && current!.ResponsiblePersonId != after.ResponsiblePersonId,
                    previousResponsibleId: previousResponsibleId, relatedPositionIds: await ChangedContextualPositionsAsync(current, after, ct),
                    factTitle: intent?.ChangedProperties.SequenceEqual(["responsiblePersonId"]) == true
                        ? "Responsable de la " + SATAxis.Application.Notifications.NotificationEventTitles.Named("Unidad", unit.Name) + " cambiado" : null,
                    beforeValues: current, afterValues: await ReadUnitModelAsync(unit, ct));
                return id.HasValue ? UseCaseResponse.Ok(confirmed) : UseCaseResponse.Created(confirmed);
            }
            var primary = scopes[0];
            var prepared = await _tasks.PrepareEntityAsync(new(nameof(OrganizationUnit), unit.Id, ExecutionQueueTypes.AccessModelReconciliation,
                primary.OperationType, $"Guardar Unidad Organizativa {after.Name}", reason,
                draft ? "{}" : JsonSerializer.Serialize(current, ModelJson), JsonSerializer.Serialize(after, ModelJson), people.Keys.Order().ToArray(),
                OperationVariant: ModelOperationVariant, ModelDefinitionJson: await UnitModelDependenciesAsync(unit, after, populationScope, ct),
                UpdateIntent: intent, BaseRowVersion: draft ? null : Convert.ToBase64String(unit.RowVersion),
                OperationTypes: scopes.Select(x => x.OperationType).Distinct(StringComparer.Ordinal).ToArray(),
                GovernanceEntityType: primary.EntityType == nameof(OrganizationUnit) ? null : primary.EntityType, PolicyScopes: scopes,
                RequiredResourcePermissionKeys: requiredPermissions), ct);
            var task = GovernedCatalogCommand.RequireTask(prepared, "No se pudo registrar la propuesta completa de la Unidad Organizativa.");
            // El trabajo recién registrado todavía no tiene reserva: aquí se fija su alcance técnico.
            var queued = _db.ExecutionQueueItems.Local.Single(x => x.PublicId == task.Id);
            queued.ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(OrganizationUnit), unit.Id, people,
                PopulationScope: populationScope, PopulationResolved: false).Write(queued.ResultJson);
            await _db.SaveChangesAsync(ct);
            await GovernedCommandApplicationCheckpoint.CaptureAsync<OrganizationUnit>(_db, queued.Id, unit.Id, ct);
            if (_audit is not null) await _audit.WriteCapturedChangeAsync("RequestOrganizationUnitChange", nameof(OrganizationUnit), unit.PublicId,
                before: draft ? null : current, after, context: new { TaskId = task.Id, Scopes = scopes }, justification: reason ?? string.Empty, cancellationToken: ct,
                required: reasonRequirements.EffectiveMode == OperationReasonMode.Required,
                message: "Se registró una propuesta completa de Unidad, Posiciones y Roles; se conserva el modelo vigente hasta su aplicación conjunta.");
            var receipt = new OrganizationUnitSaveResponse(false, "unit", unit.PublicId, task.Id, task);
            return id.HasValue ? UseCaseResponse.Accepted(receipt) : UseCaseResponse.Created(receipt);
        }, cancellationToken, IsolationLevel.Serializable);

    internal static bool IsLocalProfile(UpdateIntent? intent) => intent is { ChangedProperties.Count: > 0 }
        && intent.ChangedProperties.All(property => property is "code" or "name" or "description" or "responsiblePersonId"
            or "organizationUnitTypeId" or "companyId" or "parentId");

    internal async Task<string> ApplyLocalProfileAsync(ModelChangeRequest request, CancellationToken ct)
    {
        var change = ModelDefinitionApplication.FromRequest(request);
        using var payload = JsonDocument.Parse(request.PayloadJson);
        var intent = payload.RootElement.GetProperty("updateIntent").Deserialize<UpdateIntent>();
        if (request.EntityType != nameof(OrganizationUnit)
            || payload.RootElement.GetProperty("operationVariant").GetString() != LocalProfileVariant || !IsLocalProfile(intent))
            throw new InvalidOperationException("La solicitud no corresponde a una edición local de Unidad Organizativa.");
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
        var unit = await _db.OrganizationUnits.SingleAsync(x => x.Id == request.EntityId && !x.CreationPending, ct);
        var before = await ReadUnitModelAsync(unit, ct);
        var original = JsonSerializer.Deserialize<OrganizationUnitModelDefinition>(change.BeforeJson, ModelJson)
            ?? throw new InvalidOperationException("La solicitud no conserva los datos originales de la Unidad.");
        var after = JsonSerializer.Deserialize<OrganizationUnitModelDefinition>(change.AfterJson, ModelJson)
            ?? throw new InvalidOperationException("La solicitud no conserva los datos propuestos de la Unidad.");
        after = ResolveIndependentUnitChanges(before, original, after, intent!, () =>
        {
            change.RequireVersion(unit.RowVersion);
            GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(before, ModelJson), change.BeforeJson);
        });
        var actual = UnitModelIntent(before, after, intent!.RequestedProperties);
        GovernedModelUpdateIntent.RequireChangedProperties(intent!, actual.ChangedProperties);
        var scopes = UnitPolicyScopes(before, after);
        change.RequireOperations(payload.RootElement, scopes.Select(scope => scope.OperationType).ToArray());
        var (validation, resolved) = await ResolveAsync(ToUnitCommand(after), unit.Id, unit.OrganizationUnitTypeId, ct);
        if (validation is not null || resolved is null)
            throw new InvalidOperationException("Las referencias de la Unidad ya no permiten aplicar la solicitud aprobada.");
        var capturedDependencies = payload.RootElement.GetProperty("modelDefinitionJson").GetString()
            ?? throw new InvalidOperationException("La ficha no conserva las referencias validadas de la Unidad.");
        var dependencies = await UnitModelDependenciesAsync(unit, after, PolicyAccessReconciliationScope.Empty, ct);
        var explicitOwner = actual.ChangedProperties.Contains("responsiblePersonId") ? after.ResponsiblePersonId : null;
        GovernedModelUpdateIntent.RequireSameJson(RelevantUnitDependencies(capturedDependencies, explicitOwner),
            RelevantUnitDependencies(dependencies, explicitOwner));
        var previousResponsibleId = unit.ResponsiblePersonId;
        var continuation = OperationReasonContinuation.FromPayload(request.PayloadJson, request.PublicId)
            ?? throw new InvalidOperationException("La solicitud de Unidad no conserva la procedencia del Motivo.");
        await PersistUnitFieldsAsync(unit, resolved, after, before, intent, continuation.Reason,
            continuation.Context.Required, continuation.Context, ct);
        var effective = await ReadUnitModelAsync(unit, ct);
        await FormalCatalogNotice.CaptureAsync(_db, unit, scopes.Select(scope => scope.OperationType), [], ct,
            responsibilityChanged: previousResponsibleId != unit.ResponsiblePersonId, previousResponsibleId: previousResponsibleId,
            factTitle: actual.ChangedProperties.SequenceEqual(["responsiblePersonId"])
                ? "Responsable de la " + SATAxis.Application.Notifications.NotificationEventTitles.Named("Unidad", unit.Name) + " cambiado" : null,
            beforeValues: before, request: request, afterValues: effective);
        return JsonSerializer.Serialize(effective, ModelJson);
    }

    public Task<IReadOnlyList<long>> ApplyModelByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
            using var payload = JsonDocument.Parse(task.PayloadJson);
            if (payload.RootElement.GetProperty("operationVariant").GetString() != ModelOperationVariant)
                throw new InvalidOperationException("La tarea no contiene un comando completo de Unidad Organizativa.");
            var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
            var populations = new ModelPopulationReconciliationCheckpointService(_db);
            (task, snapshot) = await populations.ReadCommandAsync(taskId, nameof(OrganizationUnit), task.EntityId ?? 0, ct);
            var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, taskId, nameof(OrganizationUnit), task.EntityId ?? 0,
                ExecutionQueueTypes.AccessModelReconciliation, snapshot.AfterJson, UnitModelOperations, ct);
            if (checkpoint.Applied) return ModelPopulationReconciliationCheckpointService.RequireAppliedScope(task, snapshot).PersonScopes.Keys.Order().ToArray();
            var unit = await _db.OrganizationUnits.SingleAsync(x => x.Id == task.EntityId, ct); await _db.Entry(unit).ReloadAsync(ct);
            var intent = payload.RootElement.GetProperty("updateIntent").Deserialize<UpdateIntent>();
            await RequireNoUnitModelPendingAsync(unit.Id, taskId, ct, intent);
            var current = await ReadUnitModelAsync(unit, ct);
            var after = JsonSerializer.Deserialize<OrganizationUnitModelDefinition>(snapshot.AfterJson, ModelJson)
                ?? throw new InvalidOperationException("La tarea no conserva la definición completa aprobada de la Unidad.");
            var draft = unit.CreationPending;
            if (draft)
            {
                checkpoint.RequireVersion(unit.RowVersion);
                if (unit.Status != "Inactive" || current.Positions.Count != 0 || snapshot.BeforeJson != "{}"
                    || payload.RootElement.GetProperty("baseRowVersion").ValueKind != JsonValueKind.Null
                    || payload.RootElement.GetProperty("updateIntent").ValueKind != JsonValueKind.Null)
                    throw new InvalidOperationException("El alta de Unidad ya no conserva su borrador inerte.");
            }
            else
            {
                if (intent is null) throw new InvalidOperationException("La tarea no conserva la intención completa de edición.");
                var original = JsonSerializer.Deserialize<OrganizationUnitModelDefinition>(snapshot.BeforeJson, ModelJson)
                    ?? throw new InvalidOperationException("La tarea no conserva el estado original de la Unidad.");
                after = ResolveIndependentUnitChanges(current, original, after, intent, () =>
                {
                    checkpoint.RequireVersion(unit.RowVersion);
                    UpdateVersion.RequireMatch(payload.RootElement.GetProperty("baseRowVersion").GetString(), unit.RowVersion);
                    GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(current, ModelJson), snapshot.BeforeJson);
                });
                var actual = UnitModelIntent(current, after, intent.RequestedProperties);
                GovernedModelUpdateIntent.RequireChangedProperties(intent, actual.ChangedProperties);
            }
            var scopes = UnitPolicyScopes(draft ? null : current, after);
            var declared = ModelChangeApprovalRequirements.Read(payload.RootElement);
            var expected = payload.RootElement.TryGetProperty("businessPolicyScopes", out _)
                ? ModelBusinessActionScopes.Resolve(scopes, payload.RootElement) : scopes;
            if (!declared.Select(x => x.FlowKey).ToHashSet(StringComparer.Ordinal).SetEquals(expected.Select(x => x.Key)))
                throw new InvalidOperationException("Las políticas aprobadas no cubren todas las operaciones del guardado completo.");
            checkpoint.RequireOperations(scopes.Select(x => x.OperationType).Distinct(StringComparer.Ordinal).ToArray());
            var registered = PolicyAccessReconciliationCheckpoint.Read(task.ResultJson)
                ?? throw new InvalidOperationException("La Unidad no conserva el alcance registrado de su propuesta.");
            var dependencies = await UnitModelDependenciesAsync(unit, after,
                registered.PopulationScope ?? throw new InvalidOperationException("La Unidad no conserva sus destinos físicos registrados."), ct);
            var expectedDependencies = payload.RootElement.GetProperty("modelDefinitionJson").GetString() ?? "{}";
            if (!draft && scopes is [{ EntityType: nameof(OrganizationUnit), OperationType: ExecutionOperationTypes.UpdateAttributes }])
            {
                var explicitOwner = intent?.ChangedProperties.Contains("responsiblePersonId") == true ? after.ResponsiblePersonId : null;
                dependencies = RelevantUnitDependencies(dependencies, explicitOwner);
                expectedDependencies = RelevantUnitDependencies(expectedDependencies, explicitOwner);
            }
            GovernedModelUpdateIntent.RequireSameJson(dependencies, expectedDependencies);
            var (validation, resolved) = await ResolveAsync(ToUnitCommand(after), unit.Id, unit.OrganizationUnitTypeId, ct);
            if (validation is not null) throw new InvalidOperationException("La jerarquía, tipo o ámbito de la Unidad ya no permite aplicar la propuesta aprobada.");
            await ValidateUnitPositionsAsync(unit.Id, current, after, ct);
            await populations.ResolveAsync(task, snapshot, ct);
            var continuation = OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)
                ?? throw new InvalidOperationException("La propuesta de Unidad no conserva la procedencia de Motivo.");
            var previousResponsibleId = unit.ResponsiblePersonId;
            await ApplyUnitDefinitionAsync(unit, resolved!, after, draft ? null : current,
                draft ? null : payload.RootElement.GetProperty("updateIntent").Deserialize<UpdateIntent>(),
                continuation.Reason, continuation.Context.Required, continuation.Context, ct);
            var ids = ModelPopulationReconciliationCheckpointService.RequireAppliedScope(task, snapshot).PersonScopes.Keys.Order().ToArray();
            await checkpoint.CompleteAsync(_db, ids, ct);
            await FormalCatalogNotice.CaptureAsync(_db, unit, scopes.Select(scope => scope.OperationType), ids, ct, taskId,
                !draft && current.ResponsiblePersonId != after.ResponsiblePersonId, previousResponsibleId,
                await ChangedContextualPositionsAsync(draft ? null : current, after, ct),
                factTitle: !draft && UnitModelIntent(current, after, null).ChangedProperties.SequenceEqual(["responsiblePersonId"])
                    ? "Responsable de la " + SATAxis.Application.Notifications.NotificationEventTitles.Named("Unidad", unit.Name) + " cambiado" : null);
            return (IReadOnlyList<long>)ids;
        }, cancellationToken, IsolationLevel.Serializable);

    private async Task<long[]> ChangedContextualPositionsAsync(OrganizationUnitModelDefinition? before,
        OrganizationUnitModelDefinition after, CancellationToken ct)
    {
        var previous = before?.Positions.ToDictionary(position => position.PositionId, position => position.LaborRoleIds.ToHashSet()) ?? [];
        var next = after.Positions.ToDictionary(position => position.PositionId, position => position.LaborRoleIds.ToHashSet());
        var changed = previous.Keys.Concat(next.Keys).Distinct().Where(id =>
            !(previous.GetValueOrDefault(id) ?? []).SetEquals(next.GetValueOrDefault(id) ?? [])).ToArray();
        return await _db.Positions.IgnoreQueryFilters().Where(position => changed.Contains(position.PublicId)).Select(position => position.Id).ToArrayAsync(ct);
    }

    private static OrganizationUnitModelDefinition ResolveIndependentUnitChanges(OrganizationUnitModelDefinition current,
        OrganizationUnitModelDefinition original, OrganizationUnitModelDefinition proposed, UpdateIntent intent, Action requireOriginalVersion)
    {
        var intervening = UnitModelIntent(original, current, null).ChangedProperties;
        if (IndependentResponsibilityChange.AreIndependent(intent.ChangedProperties, intervening, UnitOwnerFields))
            return intent.ChangedProperties.Contains("responsiblePersonId")
                ? current with { ResponsiblePersonId = proposed.ResponsiblePersonId }
                : proposed with { ResponsiblePersonId = current.ResponsiblePersonId };
        requireOriginalVersion();
        return proposed;
    }

    internal Task<UseCaseResponse> AddPositionsAsync(Guid unitId, IReadOnlyList<OrganizationUnitPositionDefinition> additions, string? operationReason, CancellationToken cancellationToken)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var unit = await _db.OrganizationUnits.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == unitId, ct);
            if (unit is null || unit.CreationPending) return UseCaseResponse.BadRequest("La Unidad Organizativa no existe o todavía tiene un alta pendiente.");
            var before = await ReadUnitModelAsync(unit, ct);
            if (additions.Count == 0 || additions.Any(x => x.PositionId == Guid.Empty) || additions.Select(x => x.PositionId).Distinct().Count() != additions.Count)
                return UseCaseResponse.BadRequest("Debe seleccionar Posiciones válidas y sin duplicados.");
            if (before.Positions.Any(x => additions.Any(y => y.PositionId == x.PositionId)))
                return UseCaseResponse.Conflict("Una de las Posiciones seleccionadas ya está habilitada en la Unidad Organizativa.");
            var versions = await _db.OrganizationUnitPositions.AsNoTracking().Where(x => x.OrganizationUnitId == unit.Id)
                .Select(x => new OrganizationUnitPositionVersion(x.PublicId, x.RowVersion)).ToArrayAsync(ct);
            var command = ToUnitCommand(before) with { RowVersion = unit.RowVersion, Positions = before.Positions.Concat(additions).ToArray(), PositionVersions = versions, OperationReason = operationReason };
            var result = await SaveModelAsync(unitId, command, ct);
            if ((int)result.Status >= 400) return result;
            var response = result.Value as OrganizationUnitSaveResponse ?? throw new InvalidOperationException("El comando no confirmó el alta de Posiciones.");
            var selected = additions.Select(x => x.PositionId).ToArray();
            var ids = response.GovernedTask is not null ? [] : await (from pair in _db.OrganizationUnitPositions.AsNoTracking()
                join position in _db.Positions.AsNoTracking() on pair.PositionId equals position.Id
                where pair.OrganizationUnitId == unit.Id && selected.Contains(position.PublicId) orderby pair.Id select pair.PublicId).ToArrayAsync(ct);
            return UseCaseResponse.Created(new OrganizationUnitPositionCreateResponse(response.Saved, ids.Length == 1 ? ids[0] : null,
                ids.Length, additions.SelectMany(x => x.LaborRoleIds).Distinct().Count(), ids, additions.Count, response.GovernedTask));
        }, cancellationToken, IsolationLevel.Serializable);

    private static UpdateIntent UnitModelIntent(OrganizationUnitModelDefinition before, OrganizationUnitModelDefinition after, IReadOnlyList<string>? requested)
        => GovernedProfileUpdateIntent.Describe(before, after, requested?.Where(x => x != "positionVersions").ToArray());

    private Task<IReadOnlyList<string>?> RequireUnitPermissionsAsync(IReadOnlyList<ModelChangePolicyScope> scopes,
        OrganizationUnitModelDefinition? before, OrganizationUnitModelDefinition after, CancellationToken ct)
    {
        var actions = scopes.Select(scope => ModelBusinessActionScopes.Resolve(scope).OperationType);
        if (before is null && after.Positions.Count > 0) actions = actions.Append(ExecutionOperationTypes.AddPosition);
        var oldPositions = before?.Positions.Select(position => position.PositionId).ToHashSet() ?? [];
        if (after.Positions.Any(position => !oldPositions.Contains(position.PositionId) && position.LaborRoleIds.Count > 0))
            actions = actions.Append(ExecutionOperationTypes.AddContextualLaborRole);
        return CatalogResourcePermissions.RequireAsync(_permissions, nameof(OrganizationUnit), actions, ct);
    }

    private static IReadOnlyList<ModelChangePolicyScope> UnitPolicyScopes(OrganizationUnitModelDefinition? before, OrganizationUnitModelDefinition after)
    {
        var result = new List<ModelChangePolicyScope>();
        if (before is null) return [new(nameof(OrganizationUnit), ExecutionOperationTypes.Create)];
        else
        {
            var intent = UnitModelIntent(before, after, null);
            if (intent.ChangedProperties.Any(x => x is not ("positions" or "status" or "parentId"))) result.Add(new(nameof(OrganizationUnit), ExecutionOperationTypes.UpdateAttributes));
            if (intent.ChangedProperties.Contains("parentId")) result.Add(new(nameof(OrganizationUnit), ExecutionOperationTypes.Move));
            if (intent.ChangedProperties.Contains("status")) result.Add(new(nameof(OrganizationUnit), after.Status == "Active" ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate));
        }
        var old = before?.Positions.ToDictionary(x => x.PositionId) ?? [];
        var next = after.Positions.ToDictionary(x => x.PositionId);
        if (next.Keys.Except(old.Keys).Any()) result.Add(new(nameof(OrganizationUnit), ExecutionOperationTypes.AddPosition));
        if (old.Keys.Except(next.Keys).Any()) result.Add(new(nameof(OrganizationUnit), ExecutionOperationTypes.RemovePosition));
        if (next.Values.Any(x => old.TryGetValue(x.PositionId, out var retained)
            && x.LaborRoleIds.Except(retained.LaborRoleIds).Any()))
            result.Add(new(nameof(OrganizationUnit), ExecutionOperationTypes.AddContextualLaborRole));
        if (old.Values.Any(x => next.TryGetValue(x.PositionId, out var retained)
            && x.LaborRoleIds.Except(retained.LaborRoleIds).Any()))
            result.Add(new(nameof(OrganizationUnit), ExecutionOperationTypes.RemoveContextualLaborRole));
        return result;
    }

    private async Task<OrganizationUnitModelDefinition> NormalizeUnitModelAsync(OrganizationTreeNodeCommand command, ResolvedOrganizationTreeNodeCommand resolved,
        OrganizationUnitModelDefinition? current, CancellationToken ct)
    {
        var code = command.Code?.Trim() ?? ""; var name = command.Name?.Trim() ?? ""; var description = command.Description?.Trim() ?? "";
        if (code.Length is 0 or > 64 || name.Length is 0 or > 220 || description.Length > 1000)
            throw new ValidationException("El Código, Nombre o Descripción de la Unidad Organizativa no es válido.");
        var positions = command.Positions ?? current?.Positions ?? [];
        if (positions.Any(x => x is null || x.PositionId == Guid.Empty || x.LaborRoleIds is null || x.LaborRoleIds.Any(id => id == Guid.Empty)
                || x.LaborRoleIds.Distinct().Count() != x.LaborRoleIds.Count) || positions.Select(x => x.PositionId).Distinct().Count() != positions.Count)
            throw new ValidationException("La selección de Posiciones y Roles contextuales contiene elementos nulos, vacíos o duplicados.");
        var company = resolved.CompanyId.HasValue ? await _db.Companies.Where(x => x.Id == resolved.CompanyId).Select(x => (Guid?)x.PublicId).SingleAsync(ct) : null;
        return new(code, name, description, NormalizeStatus(command.Status), command.OrganizationUnitTypeId, command.ParentId, company,
            command.ResponsiblePersonId, positions.OrderBy(x => x.PositionId).Select(x => new OrganizationUnitPositionDefinition(x.PositionId, x.LaborRoleIds.Order().ToArray())).ToArray());
    }

    private async Task<OrganizationUnitModelDefinition> ReadUnitModelAsync(OrganizationUnit unit, CancellationToken ct)
    {
        var pairs = await (from pair in _db.OrganizationUnitPositions.AsNoTracking() join position in _db.Positions.IgnoreQueryFilters().AsNoTracking()
            on pair.PositionId equals position.Id where pair.OrganizationUnitId == unit.Id && !pair.IsDeleted select new { pair.Id, PositionId = position.PublicId }).ToArrayAsync(ct);
        var ids = pairs.Select(x => x.Id).ToArray();
        var roles = await (from link in _db.OrganizationUnitPositionLaborRoles.AsNoTracking() join role in _db.LaborRoles.IgnoreQueryFilters().AsNoTracking()
            on link.LaborRoleId equals role.Id where ids.Contains(link.OrganizationUnitPositionId) && !link.IsDeleted select new { PairId = link.OrganizationUnitPositionId, role.PublicId }).ToArrayAsync(ct);
        return new(unit.Code, unit.Name, unit.Description, unit.Status,
            await _db.OrganizationUnitTypes.IgnoreQueryFilters().Where(x => x.Id == unit.OrganizationUnitTypeId).Select(x => x.PublicId).SingleAsync(ct),
            unit.ParentOrganizationUnitId.HasValue ? await _db.OrganizationUnits.IgnoreQueryFilters().Where(x => x.Id == unit.ParentOrganizationUnitId).Select(x => (Guid?)x.PublicId).SingleAsync(ct) : null,
            unit.CompanyId.HasValue ? await _db.Companies.IgnoreQueryFilters().Where(x => x.Id == unit.CompanyId).Select(x => (Guid?)x.PublicId).SingleAsync(ct) : null,
            unit.ResponsiblePersonId.HasValue ? await _db.Persons.IgnoreQueryFilters().Where(x => x.Id == unit.ResponsiblePersonId).Select(x => (Guid?)x.PublicId).SingleAsync(ct) : null,
            pairs.OrderBy(x => x.PositionId).Select(x => new OrganizationUnitPositionDefinition(x.PositionId, roles.Where(y => y.PairId == x.Id).Select(y => y.PublicId).Order().ToArray())).ToArray());
    }

    private async Task RequirePositionVersionsAsync(long unitId, IReadOnlyList<OrganizationUnitPositionVersion>? versions, CancellationToken ct)
    {
        if (versions is null || versions.Any(x => x is null || x.Id == Guid.Empty || x.RowVersion is not { Length: 8 })
            || versions.Select(x => x.Id).Distinct().Count() != versions.Count)
            throw new ValidationException("Debe conservar las versiones de todas las Posiciones que abrió en la edición de la Unidad.");
        var pairs = await _db.OrganizationUnitPositions.AsNoTracking().Where(x => x.OrganizationUnitId == unitId).ToArrayAsync(ct);
        if (!pairs.Select(x => x.PublicId).ToHashSet().SetEquals(versions.Select(x => x.Id)))
            throw new ResourceVersionConflictException("La selección de Posiciones de la Unidad cambió desde su lectura.");
        foreach (var pair in pairs) UpdateVersion.RequireMatch(Convert.ToBase64String(versions.Single(x => x.Id == pair.PublicId).RowVersion), pair.RowVersion);
    }

    private async Task ValidateUnitPositionsAsync(long? unitId, OrganizationUnitModelDefinition? before, OrganizationUnitModelDefinition after, CancellationToken ct)
    {
        var positionIds = after.Positions.Select(x => x.PositionId).ToArray();
        var positions = await _db.Positions.AsNoTracking().Where(x => positionIds.Contains(x.PublicId)).ToArrayAsync(ct);
        if (positions.Length != positionIds.Length || positions.Any(x => x.Status == "Pending"))
            throw new InvalidOperationException("Una Posición seleccionada no existe o todavía tiene un alta pendiente.");
        var roleIds = after.Positions.SelectMany(x => x.LaborRoleIds).Distinct().ToArray();
        var roles = await _db.LaborRoles.AsNoTracking().Where(x => roleIds.Contains(x.PublicId)).ToArrayAsync(ct);
        if (roles.Length != roleIds.Length) throw new InvalidOperationException("Un Rol Laboral contextual no existe o fue eliminado.");
        var active = (await _db.LaborRoles.AsNoTracking().OperationallyEffective().Where(x => roleIds.Contains(x.PublicId)).Select(x => x.PublicId).ToArrayAsync(ct)).ToHashSet();
        foreach (var position in after.Positions)
        {
            var previous = before?.Positions.SingleOrDefault(x => x.PositionId == position.PositionId)?.LaborRoleIds ?? [];
            if (position.LaborRoleIds.Except(previous).Any(x => !active.Contains(x)))
                throw new InvalidOperationException("Los Roles Laborales nuevos deben estar activos y disponibles.");
        }
        if (!unitId.HasValue) return;
        var pairs = await _db.OrganizationUnitPositions.AsNoTracking().Where(x => x.OrganizationUnitId == unitId).ToArrayAsync(ct);
        var removed = pairs.Where(x => !positions.Any(y => y.Id == x.PositionId)).Select(x => x.Id).ToArray();
        if (await _db.PersonOrganizationalAssignments.AnyAsync(x => removed.Contains(x.OrganizationUnitPositionId) && (!x.ValidTo.HasValue || x.ValidTo > DateTimeOffset.UtcNow), ct))
            throw new InvalidOperationException("No se puede retirar una Posición con asignaciones de Identidades efectivas o futuras.");
    }

    private async Task RequireNoUnitModelPendingAsync(long unitId, long? exceptTaskId, CancellationToken ct, UpdateIntent? intent = null)
    {
        var pairs = await _db.OrganizationUnitPositions.AsNoTracking().Where(x => x.OrganizationUnitId == unitId).Select(x => x.Id).ToArrayAsync(ct);
        var positions = await _db.OrganizationUnitPositions.AsNoTracking().Where(x => x.OrganizationUnitId == unitId).Select(x => x.PositionId).ToArrayAsync(ct);
        if (await FormalPositionModelPendingQuery.AnyAsync(_db, positions, exceptTaskId, ct, includeUnitModels: false))
            throw new InvalidOperationException("La Unidad utiliza una Posición con otro cambio pendiente; espere su resolución.");
        var links = await _db.OrganizationUnitPositionLaborRoles.AsNoTracking().Where(x => pairs.Contains(x.OrganizationUnitPositionId)).Select(x => x.Id).ToArrayAsync(ct);
        var pending = await ExecutionQueueDependencyQuery.ReadCommitted(_db).BlockingModelOperations().IgnoreQueryFilters().AsNoTracking().Where(x => !x.IsDeleted && x.Id != exceptTaskId && PendingModelStatuses.Contains(x.Status)
            && (x.EntityType == nameof(OrganizationUnit) && x.EntityId == unitId
                || x.EntityType == nameof(OrganizationUnitPosition) && x.EntityId.HasValue && pairs.Contains(x.EntityId.Value)
                || x.EntityType == nameof(OrganizationUnitPositionLaborRole) && x.EntityId.HasValue && links.Contains(x.EntityId.Value))).ToListAsync(ct);
        if (pending.Any(x => x.EntityType != nameof(OrganizationUnit) || !IndependentResponsibilityChange.CanShare(x, intent, ModelOperationVariant, UnitOwnerFields)))
            throw new InvalidOperationException("La Unidad o una de sus Posiciones tiene un cambio pendiente; espere su resolución.");
    }

    private async Task ApplyUnitDefinitionAsync(OrganizationUnit unit, ResolvedOrganizationTreeNodeCommand resolved, OrganizationUnitModelDefinition after,
        OrganizationUnitModelDefinition? before, UpdateIntent? intent, string? reason, bool reasonRequired,
        OperationReasonContext? reasonContext, CancellationToken ct)
    {
        var pairs = await _db.OrganizationUnitPositions.Where(x => x.OrganizationUnitId == unit.Id).ToArrayAsync(ct);
        var selectedPositionIds = after.Positions.Select(x => x.PositionId).ToArray();
        var selectedRoleIds = after.Positions.SelectMany(x => x.LaborRoleIds).Distinct().ToArray();
        var positions = await _db.Positions.Where(x => selectedPositionIds.Contains(x.PublicId)).ToDictionaryAsync(x => x.PublicId, ct);
        var roles = await _db.LaborRoles.Where(x => selectedRoleIds.Contains(x.PublicId)).ToDictionaryAsync(x => x.PublicId, ct);
        foreach (var pair in pairs.Where(x => !positions.Values.Any(y => y.Id == x.PositionId)))
        {
            _db.OrganizationUnitPositionLaborRoles.RemoveRange(await _db.OrganizationUnitPositionLaborRoles.Where(x => x.OrganizationUnitPositionId == pair.Id).ToArrayAsync(ct));
            _db.OrganizationUnitPositions.Remove(pair);
        }
        foreach (var selection in after.Positions)
        {
            var pair = pairs.SingleOrDefault(x => x.PositionId == positions[selection.PositionId].Id);
            if (pair is null)
            {
                pair = new OrganizationUnitPosition { OrganizationUnitId = unit.Id, PositionId = positions[selection.PositionId].Id };
                _db.OrganizationUnitPositions.Add(pair); await _db.SaveChangesAsync(ct);
            }
            var links = await _db.OrganizationUnitPositionLaborRoles.Where(x => x.OrganizationUnitPositionId == pair.Id).ToArrayAsync(ct);
            var selected = selection.LaborRoleIds.Select(x => roles[x].Id).ToHashSet();
            _db.OrganizationUnitPositionLaborRoles.RemoveRange(links.Where(x => !selected.Contains(x.LaborRoleId)));
            foreach (var roleId in selected.Except(links.Select(x => x.LaborRoleId)))
                _db.OrganizationUnitPositionLaborRoles.Add(new OrganizationUnitPositionLaborRole { OrganizationUnitPositionId = pair.Id, LaborRoleId = roleId, Status = "Active" });
        }
        await PersistUnitFieldsAsync(unit, resolved, after, before, intent, reason, reasonRequired, reasonContext, ct);
    }

    private async Task PersistUnitFieldsAsync(OrganizationUnit unit, ResolvedOrganizationTreeNodeCommand resolved, OrganizationUnitModelDefinition after,
        OrganizationUnitModelDefinition? before, UpdateIntent? intent, string? reason, bool reasonRequired,
        OperationReasonContext? reasonContext, CancellationToken ct)
    {
        var baseVersion = unit.RowVersion.ToArray();
        unit.Code = after.Code; unit.Name = after.Name; unit.Description = after.Description; unit.Status = after.Status;
        unit.OrganizationUnitTypeId = resolved.OrganizationUnitTypeId; unit.ParentOrganizationUnitId = resolved.ParentId;
        unit.CompanyId = resolved.CompanyId; unit.ResponsiblePersonId = resolved.ResponsiblePersonId; unit.CreationPending = false;
        unit.UpdatedAt = DateTimeOffset.UtcNow; await _db.SaveChangesAsync(ct);
        if (_audit is not null)
        {
            var action = before is null ? "Create" : "Update";
            var auditContext = new { UpdateIntent = intent, RowVersion = baseVersion };
            const string message = "Se aplicó el cambio de Unidad Organizativa.";
            if (reasonContext is null)
                await _audit.WriteCapturedChangeAsync(action, nameof(OrganizationUnit), unit.PublicId,
                    before, after, auditContext, justification: reason ?? string.Empty,
                    required: reasonRequired, cancellationToken: ct, message: message);
            else
                await _audit.WriteOperationChangeAsync(action, nameof(OrganizationUnit), unit.PublicId,
                    before, after, auditContext, reason ?? string.Empty, reasonContext, ct, message: message);
        }
    }

    private static OrganizationTreeNodeCommand ToUnitCommand(OrganizationUnitModelDefinition definition) => new(definition.Code, definition.Name,
        definition.Description, definition.Status, definition.OrganizationUnitTypeId, definition.ParentId, definition.CompanyId, definition.ResponsiblePersonId);
}
