using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations.ModelDefinitions;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class BusinessApplicationManagementService
{
    private Task<bool> HasTemplateDependencyAsync(AggregateState before, SaveBusinessApplicationDefinitionRequest command,
        IReadOnlyList<TechnicalProfileEdit> edits, IReadOnlyList<ModelApprovalTargetScope> targets, CancellationToken ct)
        => HasTemplateDependencyAsync(before.Profile, command.Application,
            before.Connectors.Select(x => x.ConnectorId).Concat(command.Application.ConnectorIds ?? []).Distinct().ToArray(),
            edits, targets, ct);

    private Task<bool> HasTemplateDependencyAsync(BusinessApplicationProfileDefinition before, SaveBusinessApplicationRequest after,
        Guid[] connectorIds,
        IReadOnlyList<TechnicalProfileEdit> edits, IReadOnlyList<ModelApprovalTargetScope> targets, CancellationToken ct)
    {
        var properties = ApplicationProfileIntent(before, after).ChangedProperties;
        var inputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (properties.Contains("name")) inputs.Add("applicationName");
        if (properties.Contains("description")) inputs.UnionWith(["applicationDescription", "description"]);
        foreach (var edit in edits)
        {
            if (edit.Intent?.ChangedProperties.Contains("name") == true)
                inputs.Add(edit.EntityType == nameof(TechnicalRole) ? "roleName" : "permissionName");
            if (edit.Intent?.ChangedProperties.Contains("description") == true)
                inputs.UnionWith([edit.EntityType == nameof(TechnicalRole) ? "roleDescription" : "permissionDescription", "description"]);
        }
        var targetIds = targets.SelectMany(x => x.Targets).Select(x => x.ConnectorId).Distinct().ToArray();
        return TechnicalTemplateDependency.UsesAsync(_db,
            _db.Connectors.Where(x => connectorIds.Contains(x.PublicId) || targetIds.Contains(x.Id)), inputs, ct);
    }

    internal static bool IsLocalDefinitionScope(ModelChangePolicyScope scope) => scope.EntityType switch
    {
        nameof(BusinessApplication) => scope.OperationType is ExecutionOperationTypes.UpdateAttributes
            or ExecutionOperationTypes.UpdateConnectors or ExecutionOperationTypes.UpdateExternalIdentifier,
        nameof(TechnicalRole) or nameof(TechnicalPermission) => scope.OperationType == ExecutionOperationTypes.UpdateAttributes,
        _ => false
    };

    private async Task RequireLocalConnectorChangesAsync(BusinessApplication current, AggregateState before,
        SaveBusinessApplicationDefinitionRequest command, CancellationToken ct)
    {
        var existing = before.Connectors.Select(x => x.ConnectorId).ToHashSet();
        var selected = command.Application.ConnectorIds!.ToHashSet();
        var added = selected.Except(existing).ToArray();
        var removed = existing.Except(selected).ToArray();
        if (added.Length > 0 && await _db.Connectors.CountAsync(x => added.Contains(x.PublicId) && !x.CreationPending, ct) != added.Length)
            throw new InvalidOperationException("No se encontró un Conector seleccionado disponible para asociar.");
        if (removed.Length == 0) return;
        var links = await _db.BusinessApplicationConnectors.AsNoTracking()
            .Where(x => x.BusinessApplicationId == current.Id && removed.Contains(x.Connector.PublicId)).ToArrayAsync(ct);
        var lifecycle = (TechnicalCatalogLifecycleService)CreateLifecycle();
        foreach (var link in links)
            BusinessApplicationDefinitionService.EnsureSuccess(await lifecycle.ValidateBusinessApplicationConnectorDeleteBlockersAsync(link, ct));
    }

    private async Task<BusinessApplicationDefinitionSaveResult> RegisterLocalDefinitionAsync(BusinessApplication current,
        AggregateState before, SaveBusinessApplicationDefinitionRequest command, IReadOnlyList<ModelChangePolicyScope> scopes,
        ModelApprovalTargetScope[] targets, TechnicalProfileEdit[] technicalEdits, IReadOnlyList<string>? requiredPermissions,
        Guid key, bool reasonRequired, CancellationToken ct)
    {
        var technicalOnly = technicalEdits.Length > 0 && scopes.All(x =>
            x.EntityType is nameof(TechnicalPermission) or nameof(TechnicalRole)
            && x.OperationType == ExecutionOperationTypes.UpdateAttributes)
            && ApplicationProfileIntent(before.Profile, command.Application).ChangedProperties.Count == 0;
        var metadata = new ModelMetadata(scopes.ToArray(), await ReadDependenciesAsync(command, ct),
            command.RequestedProperties?.ToArray(), ApplicationDefinitionCommandMetadata.From(command), technicalEdits,
            IndependentApplicationDescription: technicalOnly);
        var beforeModel = new ModelEnvelope(before, null);
        var afterModel = new ModelEnvelope(before, BusinessApplicationDefinition.From(command));
        var tasks = (AccessChangeTaskApplicationService)_tasks!;
        var model = await tasks.RegisterLocalAsync(current, new(nameof(BusinessApplication), current.Id,
            ExecutionQueueTypes.OperationalCatalogLifecycle, scopes[0].OperationType,
            $"Guardar definición de la Aplicación '{command.Application.Name}'", command.Reason,
            JsonSerializer.Serialize(beforeModel, ModelJson), JsonSerializer.Serialize(afterModel, ModelJson), [],
            OperationVariant: ModelVariant, ModelDefinitionJson: JsonSerializer.Serialize(metadata, ModelJson),
            BaseRowVersion: command.RowVersion, OperationTypes: scopes.Select(x => x.OperationType).Distinct().ToArray(),
            PolicyScopes: scopes, ApprovalTargetScopes: targets, RequiredResourcePermissionKeys: requiredPermissions), key, ct);
        await _audit.WriteCapturedChangeAsync("RequestBusinessApplicationDefinition", nameof(BusinessApplication),
            current.PublicId, beforeModel, afterModel, new { TaskId = model.PublicId, Scopes = scopes },
            command.Reason ?? "", reasonRequired, ct);
        return new BusinessApplicationDefinitionSaveResult(current, 1) { GovernedTask = await tasks.LocalDetailAsync(model, ct) };
    }

    internal Task<string> ApplyLocalApplicationAsync(ModelChangeRequest request, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(request.PayloadJson);
        return payload.RootElement.GetProperty("operationVariant").GetString() == ModelVariant
            ? ApplyLocalDefinitionAsync(request, ct) : ApplyLocalProfileAsync(request, ct);
    }

    private async Task<string> ApplyLocalDefinitionAsync(ModelChangeRequest request, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(request.PayloadJson);
        var root = payload.RootElement;
        var change = ModelDefinitionApplication.FromRequest(request);
        var metadata = JsonSerializer.Deserialize<ModelMetadata>(root.GetProperty("modelDefinitionJson").GetString()!, ModelJson)!;
        var technicalEdits = metadata.LocalTechnicalEdits;
        var approvedScopes = root.GetProperty("policyScopes").Deserialize<ModelChangePolicyScope[]>(ModelJson)!;
        if (request.EntityType != nameof(BusinessApplication) || metadata.Scopes.Length == 0
            || !metadata.Scopes.All(IsLocalDefinitionScope) || !metadata.Scopes.SequenceEqual(approvedScopes)
            || technicalEdits is null || technicalEdits.Any(x => !LocalDescriptiveModelChange.Matches(x.EntityType, x.Intent)))
            throw new InvalidOperationException("La solicitud no conserva el alcance local aprobado de la Aplicación.");
        change.RequireOperations(root, metadata.Scopes.Select(x => x.OperationType).Distinct().ToArray());
        change.RequireBaseVersion(root.GetProperty("baseRowVersion").GetString());
        var proposal = JsonSerializer.Deserialize<ModelEnvelope>(change.AfterJson, ModelJson)?.Definition
            ?? throw new InvalidOperationException("Falta la definición de Aplicación aprobada.");
        var command = proposal.ToRequest(change.Version, metadata.Authority) with { RequestedProperties = metadata.RequestedProperties };
        var current = await _db.BusinessApplications.AsNoTracking().SingleAsync(x => x.Id == request.EntityId && !x.CreationPending, ct);
        await HydratePublicIdentifiersAsync([current], ct);
        var models = CreateTechnicalModels();
        var before = await ReadAggregateAsync(current, models, ct);
        var comparable = before;
        if (metadata.IndependentApplicationDescription)
        {
            var baseline = JsonSerializer.Deserialize<ModelEnvelope>(change.BeforeJson, ModelJson)!.Baseline;
            if (technicalEdits.Length == 0 || metadata.Scopes.Any(x =>
                    x.EntityType is not (nameof(TechnicalPermission) or nameof(TechnicalRole))
                    || x.OperationType != ExecutionOperationTypes.UpdateAttributes)
                || ApplicationProfileIntent(baseline.Profile, command.Application).ChangedProperties.Count != 0)
                throw new InvalidOperationException("La propuesta no se limita a cambios técnicos de la Aplicación.");
            // Se comparan las colecciones completas, su composición y las versiones de sus miembros.
            // El único dato externo a esa decisión es la descripción de la propia Aplicación.
            comparable = before with { Profile = before.Profile with { Description = baseline.Profile.Description } };
            command = command with { RowVersion = Convert.ToBase64String(current.RowVersion),
                Application = command.Application with { Description = before.Profile.Description } };
        }
        else change.RequireVersion(current.RowVersion);
        GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(new ModelEnvelope(comparable, null), ModelJson), change.BeforeJson);
        if (!metadata.Dependencies.SequenceEqual(await ReadDependenciesAsync(command, ct)))
            throw new ResourceVersionConflictException("Cambió una referencia de la definición aprobada. Recargue y revise la propuesta.");
        var targets = root.GetProperty("approvalTargetScopes").Deserialize<ModelApprovalTargetScope[]>(ModelJson)!;
        if (await HasTemplateDependencyAsync(before, command, technicalEdits, targets, ct))
            throw new ResourceVersionConflictException("Una plantilla técnica usa un nombre de la definición aprobada. Revise el destino antes de registrar el cambio.");
        var noticeDestinations = metadata.Scopes.Any(x => x.EntityType != nameof(BusinessApplication)
            || x.OperationType is ExecutionOperationTypes.UpdateConnectors or ExecutionOperationTypes.UpdateExternalIdentifier);
        var noticeBefore = await CatalogResponsibilityNotice.ReadApplicationAsync(_db, current, noticeDestinations, ct);
        BusinessApplicationDefinitionSaveResult result;
        using (new BusinessApplicationDefinitionExecution(_db, current.PublicId, true,
            requestedProperties: metadata.RequestedProperties, operationReason: change.OperationReason,
            localTechnicalProfiles: true))
            result = await new BusinessApplicationDefinitionService(_db, this, models, CreateLifecycle()).SaveAsync(current.PublicId, command, ct);
        if (result.PendingChanges != 0)
            throw new InvalidOperationException("La aplicación directa intentó registrar otra propuesta.");
        var after = await ReadAggregateAsync(result.Application, models, ct);
        if (ApplicationProfileIntent(after.Profile, command.Application).ChangedProperties.Count != 0)
            throw new InvalidOperationException("La Aplicación no conserva el perfil aprobado.");
        RequireLocalTechnicalEffects(before, after);
        RequireLocalConnectorEffects(before, after, command);
        await _audit.WriteOperationChangeAsync("ApplyBusinessApplicationDefinition", nameof(BusinessApplication), current.PublicId,
            new ModelEnvelope(before, null), new ModelEnvelope(after, null), new { TaskId = request.PublicId, metadata.Scopes },
            change.OperationReason.Reason ?? "", change.OperationReason.Context, ct,
            message: "Se aplicó la definición de la Aplicación en una sola operación.");
        await FormalCatalogNotice.CaptureAsync(_db, result.Application, metadata.Scopes.Select(x => x.OperationType), [], ct,
            contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, noticeBefore,
                await CatalogResponsibilityNotice.ReadApplicationAsync(_db, result.Application, noticeDestinations, ct), ct),
            beforeValues: new ModelEnvelope(before, null), afterValues: new ModelEnvelope(after, null),
            request: request, noticeActions: metadata.Scopes);
        return JsonSerializer.Serialize(new ModelEnvelope(after, null), ModelJson);
    }

    private static void RequireLocalTechnicalEffects(AggregateState before, AggregateState after)
    {
        var roles = after.Roles.ToDictionary(row => row.Id);
        var permissions = after.Permissions.ToDictionary(row => row.Id);
        if (roles.Count != before.Roles.Length || permissions.Count != before.Permissions.Length
            || !before.Roles.All(row => roles.TryGetValue(row.Id, out var current)
                && SameDefinition(row.Definition, current.Definition with
                { Name = row.Definition.Name, Description = row.Definition.Description, Criticality = row.Definition.Criticality }))
            || !before.Permissions.All(row => permissions.TryGetValue(row.Id, out var current)
                && SameDefinition(row.Definition, current.Definition with
                { Name = row.Definition.Name, Description = row.Definition.Description, Criticality = row.Definition.Criticality })))
            throw new InvalidOperationException("La definición cambió la composición o el destino técnico de la Aplicación.");

        static bool SameDefinition<T>(T left, T right) =>
            JsonSerializer.Serialize(left, ModelJson) == JsonSerializer.Serialize(right, ModelJson);
    }

    private static void RequireLocalConnectorEffects(AggregateState before, AggregateState after, SaveBusinessApplicationDefinitionRequest command)
    {
        var identifiers = before.Connectors.ToDictionary(x => x.ConnectorId, x => x.ExternalApplicationIdentifier);
        foreach (var change in command.ConnectorConfigurations ?? []) identifiers[change.ConnectorId] = change.ExternalApplicationIdentifier;
        if (!after.Connectors.Select(x => x.ConnectorId).ToHashSet().SetEquals(command.Application.ConnectorIds!)
            || after.Connectors.Any(x => x.ExternalApplicationIdentifier != identifiers.GetValueOrDefault(x.ConnectorId, "")))
            throw new InvalidOperationException("La Aplicación no conserva los vínculos e identificadores aprobados.");
    }
}
