using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations.ModelDefinitions;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class BusinessApplicationManagementService
{
    public Task<IReadOnlyList<long>> PrepareModelPopulationAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync<IReadOnlyList<long>>(_db, async ct =>
    {
        using var phase = new PersistenceConcurrencyPhase("Preparación del alcance de Aplicación", false);
        var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
        using var payload = JsonDocument.Parse(task.PayloadJson);
        if (task.Status != ExecutionQueueStatuses.Running || task.EntityType != nameof(BusinessApplication)
            || task.JobType != ExecutionQueueTypes.AccessModelReconciliation || payload.RootElement.GetProperty("operationVariant").GetString() != ModelVariant)
            throw new InvalidOperationException("La tarea no puede preparar el alcance de la definición de Aplicación.");
        var snapshot = await _db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
        if (snapshot.EntityType != task.EntityType || snapshot.EntityId != task.EntityId || snapshot.RevertedAt.HasValue)
            throw new InvalidOperationException("El comprobante no corresponde a la definición de Aplicación.");
        var checkpoint = PolicyActivationPopulationCheckpoint.Read(snapshot.ApplicationCheckpointJson);
        if (checkpoint is not null)
        {
            if (checkpoint.EntityType != nameof(BusinessApplication) || checkpoint.EntityId != task.EntityId)
                throw new InvalidOperationException("La población persistida no corresponde a la definición de Aplicación.");
            return checkpoint.PersonIds.Order().ToArray();
        }
        var metadata = JsonSerializer.Deserialize<ModelMetadata>(payload.RootElement.GetProperty("modelDefinitionJson").GetString()!, ModelJson)!;
        var definition = JsonSerializer.Deserialize<ModelEnvelope>(payload.RootElement.GetProperty("afterJson").GetString()!, ModelJson)!.Definition!
            .ToRequest(Convert.ToBase64String(GovernedModelUpdateIntent.ReadVersionForApplication(task, snapshot)), metadata.Authority);
        if (snapshot.AppliedAt.HasValue)
            throw new InvalidOperationException("La definición aplicada no conserva su población SoD original.");
        var application = await _db.BusinessApplications.AsNoTracking().SingleAsync(x => x.Id == task.EntityId, ct);
        var people = await ReadDefinitionPopulationAsync(application, definition, ct);
        var proposed = payload.RootElement.GetProperty("personIds").Deserialize<long[]>() ?? [];
        var all = people.Concat(proposed).Distinct().Order().ToArray();
        snapshot.ApplicationCheckpointJson = new PolicyActivationPopulationCheckpoint(nameof(BusinessApplication), task.EntityId.Value, all)
            .Write(snapshot.ApplicationCheckpointJson);
        await _db.SaveChangesAsync(ct);
        return all;
    }, cancellationToken, IsolationLevel.Serializable);

    public Task<BusinessApplicationModelApplicationResult> ApplyDefinitionModelAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            using var phase = new PersistenceConcurrencyPhase("Aplicación de la definición de Aplicación", false);
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
            var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
            var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, taskId, nameof(BusinessApplication), task.EntityId ?? 0,
                ExecutionQueueTypes.AccessModelReconciliation, snapshot.AfterJson, ExecutionOperationTypes.All, ct);
            if (checkpoint.Applied)
            {
                var state = JsonNode.Parse(snapshot.ApplicationCheckpointJson!)!;
                return new(checkpoint.PersonIds, state["reconciliationScope"]!.Deserialize<PolicyAccessReconciliationScope>()!);
            }
            using var payload = JsonDocument.Parse(task.PayloadJson);
            if (payload.RootElement.GetProperty("operationVariant").GetString() != ModelVariant)
                throw new InvalidOperationException("La tarea no contiene una definición completa de Aplicación.");
            var metadata = JsonSerializer.Deserialize<ModelMetadata>(payload.RootElement.GetProperty("modelDefinitionJson").GetString()!, ModelJson)!;
            var request = JsonSerializer.Deserialize<ModelEnvelope>(snapshot.AfterJson, ModelJson)!.Definition!
                .ToRequest(Convert.ToBase64String(GovernedModelUpdateIntent.ReadVersionForApplication(task, snapshot)), metadata.Authority) with { RequestedProperties = metadata.RequestedProperties };
            var current = await _db.BusinessApplications.AsNoTracking().SingleAsync(x => x.Id == task.EntityId, ct);
            await HydratePublicIdentifiersAsync([current], ct);
            var noticeDestinations = metadata.Scopes.Any(x => x.EntityType is nameof(TechnicalRole) or nameof(TechnicalPermission)
                || x.OperationType is ExecutionOperationTypes.UpdateConnectors or ExecutionOperationTypes.UpdateExternalIdentifier);
            var noticeBefore = current.CreationPending ? null : await CatalogResponsibilityNotice.ReadApplicationAsync(_db, current, noticeDestinations, ct);
            var models = CreateTechnicalModels(); var lifecycle = CreateLifecycle();
            var before = await ReadAggregateAsync(current, models, ct);
            IReadOnlyList<string>? profileChanges = null;
            if (current.CreationPending)
            {
                checkpoint.RequireVersion(current.RowVersion);
                if (snapshot.BeforeJson != "{}" || current.Status != "Inactive") throw new InvalidOperationException("El alta no conserva su reserva inactiva.");
            }
            else
            {
                var original = JsonSerializer.Deserialize<ModelEnvelope>(snapshot.BeforeJson, ModelJson)!.Baseline;
                if (IsApplicationAttributesOnly(metadata.Scopes))
                    profileChanges = ApplicationProfileIntent(original.Profile, request.Application).ChangedProperties;
                var intervening = ApplicationProfileIntent(original.Profile, before.Profile.ToRequest()).ChangedProperties;
                if (profileChanges is not null && IndependentResponsibilityChange.AreIndependent(profileChanges, intervening, ModelOwnerFields))
                {
                    GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(new ModelEnvelope(before with { Profile = original.Profile }, null), ModelJson), snapshot.BeforeJson);
                    var effective = before.Profile.ToRequest();
                    request = request with
                    {
                        RowVersion = Convert.ToBase64String(current.RowVersion),
                        Application = profileChanges.All(ModelOwnerFields.Contains)
                            ? effective with
                            {
                                ConnectorIds = request.Application.ConnectorIds,
                                FunctionalOwnerPersonId = profileChanges.Contains("functionalOwnerPersonId") ? request.Application.FunctionalOwnerPersonId : effective.FunctionalOwnerPersonId,
                                TechnicalOwnerPersonId = profileChanges.Contains("technicalOwnerPersonId") ? request.Application.TechnicalOwnerPersonId : effective.TechnicalOwnerPersonId
                            }
                            : request.Application with
                            {
                                FunctionalOwnerPersonId = effective.FunctionalOwnerPersonId, TechnicalOwnerPersonId = effective.TechnicalOwnerPersonId
                            }
                    };
                }
                else
                {
                    checkpoint.RequireVersion(current.RowVersion);
                    GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(new ModelEnvelope(before, null), ModelJson), snapshot.BeforeJson);
                }
            }
            var scopes = await DescribeModelAsync(current, before, request, models, lifecycle, current.CreationPending, ct, originTaskId: taskId);
            checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, taskId, nameof(BusinessApplication), task.EntityId ?? 0,
                ExecutionQueueTypes.AccessModelReconciliation, snapshot.AfterJson, ExecutionOperationTypes.All, ct);
            if (!scopes.Select(x => x.Key).ToHashSet().SetEquals(metadata.Scopes.Select(x => x.Key)))
                throw new InvalidOperationException("Las políticas aprobadas no cubren los cambios actuales de la definición.");
            checkpoint.RequireOperations(scopes.Select(x => x.OperationType).Distinct().ToArray());
            var storedScopes = payload.RootElement.GetProperty("policyScopes").Deserialize<ModelChangePolicyScope[]>(ModelJson)!;
            if (!storedScopes.Select(x => x.Key).ToHashSet().SetEquals(scopes.Select(x => x.Key)))
                throw new InvalidOperationException("Los ámbitos aprobados de la definición fueron alterados.");
            var dependencies = await ReadDependenciesAsync(request, ct);
            if (profileChanges is not null)
            {
                var explicitOwners = new[]
                {
                    profileChanges.Contains("functionalOwnerPersonId") ? request.Application.FunctionalOwnerPersonId : null,
                    profileChanges.Contains("technicalOwnerPersonId") ? request.Application.TechnicalOwnerPersonId : null
                };
                bool Required(DependencyVersion dependency) => dependency.Type != nameof(Person) || explicitOwners.Contains(dependency.Id);
                metadata = metadata with { Dependencies = metadata.Dependencies.Where(Required).ToArray() };
                dependencies = dependencies.Where(Required).ToArray();
            }
            if (!metadata.Dependencies.SequenceEqual(dependencies))
                throw new ResourceVersionConflictException("Cambió una referencia de la definición aprobada. Recargue y revise la propuesta.");
            var population = PolicyActivationPopulationCheckpoint.Read(snapshot.ApplicationCheckpointJson)
                ?? throw new InvalidOperationException("La definición no conserva la población que debe validar SoD.");
            if (population.EntityType != nameof(BusinessApplication) || population.EntityId != current.Id)
                throw new InvalidOperationException("La población SoD no corresponde a la Aplicación.");
            var affectedRoots = await ReadDefinitionRootsAsync(current, request, ct);
            var oldCatalog = await ReadApplicationAccessCatalogAsync(current.Id, ct);
            var originalTargets = await ReadDefinitionTargetsAsync(current.Id, affectedRoots, oldCatalog, ct);
            var previousPeople = new Dictionary<AccessRoot, IReadOnlyList<long>>();
            var populationQuery = new AccessImpactPopulationQuery(_db);
            foreach (var (root, targets) in originalTargets)
                if (targets.HasTechnicalTargets)
                    previousPeople[root] = await populationQuery.GetForTechnicalRootAsync(root.Id, root.IsRole, ct);
            using (var authority = new BusinessApplicationDefinitionExecution(_db, current.PublicId, true, taskId, metadata.RequestedProperties, current.CreationPending, checkpoint.OperationReason))
                await new BusinessApplicationDefinitionService(_db, this, models, lifecycle).SaveAsync(current.PublicId, request, ct);
            var newCatalog = await ReadApplicationAccessCatalogAsync(current.Id, ct);
            affectedRoots.UnionWith(newCatalog.Except(oldCatalog));
            var newTargets = await ReadDefinitionTargetsAsync(current.Id, affectedRoots, newCatalog, ct);
            var (scope, personScopes) = await ResolveDefinitionChangesAsync(originalTargets, newTargets, previousPeople, ct);
            var people = personScopes.Keys.Order().ToArray();
            await checkpoint.CompleteAsync(_db, people, ct);
            var applied = await _db.AccessChangeEntitySnapshots.SingleAsync(x => x.Id == snapshot.Id, ct);
            var stateJson = JsonNode.Parse(applied.ApplicationCheckpointJson!)!.AsObject();
            stateJson["reconciliationScope"] = JsonSerializer.SerializeToNode(scope);
            applied.ApplicationCheckpointJson = new PolicyAccessReconciliationCheckpoint(nameof(BusinessApplication), current.Id,
                personScopes).Write(stateJson.ToJsonString());
            await _db.SaveChangesAsync(ct);
            var appliedReason = OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)
                ?? throw new InvalidOperationException("La tarea de definición no conserva la procedencia de Motivo.");
            var auditBefore = new ModelEnvelope(before, null);
            var auditAfter = new ModelEnvelope(before, BusinessApplicationDefinition.From(request));
            await _audit.WriteOperationChangeAsync("ApplyBusinessApplicationDefinition", nameof(BusinessApplication), current.PublicId,
                auditBefore, auditAfter, new { TaskId = task.PublicId, Scopes = scopes }, appliedReason.Reason, appliedReason.Context, ct,
                message: "Se aplicó la definición completa de la Aplicación bajo todas sus políticas aprobadas.");
            var appliedApplication = await _db.BusinessApplications.SingleAsync(x => x.Id == current.Id, ct);
            await FormalCatalogNotice.CaptureAsync(_db, appliedApplication, scopes.Select(x => x.OperationType), people, ct, taskId,
                contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, noticeBefore, await CatalogResponsibilityNotice.ReadApplicationAsync(_db, appliedApplication, noticeDestinations, ct), ct), beforeValues: noticeBefore?.PublicValues,
                noticeActions: scopes);
            return new BusinessApplicationModelApplicationResult(people, scope);
        }, cancellationToken, IsolationLevel.Serializable);

    public async Task ValidateModelResultAsync(long taskId, BusinessApplicationModelApplicationResult result, CancellationToken cancellationToken = default)
    {
        if (_db.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("El resultado se valida después de confirmar la transacción del modelo.");
        var task = await _db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, cancellationToken);
        if (task.Status != ExecutionQueueStatuses.Running || task.EntityType != nameof(BusinessApplication))
            throw new InvalidOperationException("La tarea ya no puede validar el alcance de su definición.");
        var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, cancellationToken);
        if (!snapshot.AppliedAt.HasValue || snapshot.EntityType != task.EntityType || snapshot.EntityId != task.EntityId)
            throw new InvalidOperationException("La definición debe estar aplicada antes de publicar su alcance operativo.");
        var state = JsonNode.Parse(snapshot.ApplicationCheckpointJson!)!;
        var frozen = new BusinessApplicationModelApplicationResult(state["personIds"]!.Deserialize<long[]>()!,
            state["reconciliationScope"]!.Deserialize<PolicyAccessReconciliationScope>()!);
        GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(frozen), JsonSerializer.Serialize(result));
        var previous = PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson)
            ?? throw new InvalidOperationException("La definición aplicada no conserva su alcance de reconciliación.");
        if (previous.EntityType != nameof(BusinessApplication) || previous.EntityId != task.EntityId
            || !previous.PopulationResolved || !previous.PersonScopes.Keys.Order().SequenceEqual(result.PersonIds)
            || previous.PersonScopes.Values.Any(x => x.RequestedTechnicalRoleIds.Count > 0 || x.ReconcileRemovedTargets
                || (x.RemovedRequestedTechnicalRoleIds?.Count ?? 0) > 0 || x.ReconcileAccountSelection
                || x.AccountIds is not null || x.SynchronizationTargets is not null))
            throw new InvalidOperationException("El alcance individual no corresponde a la definición de la Aplicación.");
        var authorized = FormalAssignmentReconciliationCheckpointService.MergePhysicalScopes([result.ReconciliationScope]);
        var combined = FormalAssignmentReconciliationCheckpointService.MergePhysicalScopes(previous.PersonScopes.Values.Append(authorized));
        GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(authorized), JsonSerializer.Serialize(combined));
    }
}
