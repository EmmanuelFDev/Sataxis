using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class TechnicalAccessModelService
{
    internal const string LocalOperationsVariant = "TechnicalOperationLimits";
    private static readonly JsonSerializerOptions LocalOperationsJson = GovernedCatalogCommand.Json;

    internal sealed record OperationAuthority(Guid BusinessApplicationId, Guid ConnectorId, Guid TechnicalAccessResourceId,
        long InternalConnectionId, string ConnectorVersion, string ConnectionVersion, string LinkVersion, string ResourceVersion);
    private sealed record OperationLimits(string OperationType, int? TimeoutSeconds, int? MaxRetries, string? IdempotencyMode);
    private sealed record OperationDefinition(string OperationType, string? Source, string? ExecutionMode, string? TargetScope,
        string? CommandTemplate, string Status, bool AllowsLimits, OperationLimits? Limits);
    private sealed record OperationSnapshot(string AuthorityHash, OperationLimits[] Operations);

    private static OperationDefinition[] RoleOperationDefinitions(IEnumerable<TechnicalRoleOperationModel> operations) =>
        operations.Select(PutTechnicalRoleOperationRequest.From).Where(value => !PutTechnicalRoleOperationRequest.IsInheritedDefault(value))
            .OrderBy(value => value.OperationType, StringComparer.Ordinal).Select(value => new OperationDefinition(
                value.OperationType, value.ConfigurationSource, value.ExecutionMode, value.TargetScope, value.CommandTemplate, value.Status,
                value.ConfigurationSource == TechnicalRoleOperationConfigurationSources.Override && value.Status == "Active",
                new(value.OperationType, value.TimeoutSeconds, value.MaxRetries, value.IdempotencyMode))).ToArray();

    private static OperationDefinition[] PermissionOperationDefinitions(IEnumerable<TechnicalPermissionOperationModel> operations) =>
        operations.Select(PutTechnicalPermissionOperationRequest.From).OrderBy(value => value.OperationType, StringComparer.Ordinal)
            .Select(value => new OperationDefinition(value.OperationType, null, value.ExecutionMode, null, value.CommandTemplate, value.Status,
                value.ExecutionMode == TechnicalPermissionExecutionModes.Automatic && value.Status == "Active",
                new(value.OperationType, value.TimeoutSeconds, value.MaxRetries, value.IdempotencyMode))).ToArray();

    internal static bool IsLocalOperationsIntent(UpdateIntent? intent) => intent?.ChangedProperties.SequenceEqual(["operations"]) == true;

    private async Task<AccessChangeTaskDto?> PrepareLocalLimitsAsync<TEntity>(TEntity entity, long connectorId, long applicationId, long resourceId,
        OperationDefinition[] current, OperationDefinition[] proposed, UpdateIntent intent, string? reason, Guid key, CancellationToken ct)
        where TEntity : PublicEntity
    {
        if (!SameOperationAuthority(current, proposed)) return null;
        var changes = proposed.Zip(current).Where(pair => pair.First.Limits != pair.Second.Limits).ToArray();
        if (changes.Length == 0 || changes.Any(pair => !pair.First.AllowsLimits)) return null;
        var authority = await ReadOperationAuthorityAsync(connectorId, applicationId, resourceId, ct);
        await RequireNoRunningOperationsAsync(connectorId, authority.InternalConnectionId, ct);
        var type = typeof(TEntity).Name;
        var before = OperationSnapshotFor(current, changes.Select(pair => pair.Second.OperationType));
        var after = before with { Operations = changes.Select(pair => NormalizeLimits(pair.First.Limits!)).ToArray() };
        if (before.Operations.SequenceEqual(after.Operations)) return null;
        var tasks = (AccessChangeTaskApplicationService)_tasks;
        var request = await tasks.RegisterLocalAsync(entity, new(type, entity.Id,
            type == nameof(TechnicalRole) ? ExecutionQueueTypes.RoleModelApplication : ExecutionQueueTypes.PermissionModelApplication,
            ExecutionOperationTypes.UpdateAttributes, "Actualizar parámetros de operaciones técnicas", reason,
            SerializeOperations(before), SerializeOperations(after), [], OperationVariant: LocalOperationsVariant,
            ModelDefinitionJson: SerializeOperations(authority), UpdateIntent: intent, BaseRowVersion: Convert.ToBase64String(entity.RowVersion)), key, ct);
        var operationReason = OperationReasonContinuation.FromPayload(request.PayloadJson, request.PublicId)
            ?? throw new InvalidOperationException("La solicitud no conserva la procedencia del Motivo.");
        await _audit.WriteOperationReasonAsync("RequestTechnicalOperationLimits", type, entity.PublicId, before, after,
            operationReason.Reason, operationReason.Context, ct);
        return await tasks.LocalDetailAsync(request, ct);
    }

    internal async Task<string> ApplyLocalLimitsAsync(ModelChangeRequest request, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(request.PayloadJson);
        var root = payload.RootElement;
        if (request.OperationType != ExecutionOperationTypes.UpdateAttributes
            || root.GetProperty("operationVariant").GetString() != LocalOperationsVariant
            || !IsLocalOperationsIntent(root.GetProperty("updateIntent").Deserialize<UpdateIntent>()))
            throw new InvalidOperationException("La solicitud no contiene una edición local de parámetros técnicos.");
        var change = ModelDefinitionApplication.FromRequest(request);
        change.RequireOperations(root, [ExecutionOperationTypes.UpdateAttributes]);
        var before = JsonSerializer.Deserialize<OperationSnapshot>(change.BeforeJson, LocalOperationsJson)!;
        var after = JsonSerializer.Deserialize<OperationSnapshot>(change.AfterJson, LocalOperationsJson)!;
        var stored = root.GetProperty("modelDefinitionJson").GetString()!;
        var edits = after.Operations.Select(NormalizeLimits).ToDictionary(value => value.OperationType, StringComparer.Ordinal);
        if (edits.Count == 0 || !before.Operations.Select(value => value.OperationType).ToHashSet(StringComparer.Ordinal).SetEquals(edits.Keys)
            || before.AuthorityHash != after.AuthorityHash || !after.Operations.SequenceEqual(edits.Values))
            throw new InvalidOperationException("Los parámetros técnicos no coinciden con la propuesta aprobada.");

        PublicEntity entity;
        IEnumerable<(Guid ApplicationId, Guid ConnectorId)> destinations;
        if (request.EntityType == nameof(TechnicalRole))
        {
            var role = await _db.TechnicalRoles.SingleAsync(value => value.Id == request.EntityId, ct);
            var current = await GetTechnicalRoleByInternalIdAsync(role.Id, ct)
                ?? throw new ResourceVersionConflictException("El Rol Técnico ya no está disponible.");
            var scope = await ValidateOperationTargetAsync(role, current.InternalConnectorId ?? 0,
                current.InternalBusinessApplicationId ?? 0, current.InternalTechnicalAccessResourceId ?? 0,
                RoleOperationDefinitions(current.Operations ?? []), ct);
            var operations = (current.Operations ?? []).Select(value => edits.TryGetValue(value.OperationType, out var limits)
                ? value with { TimeoutSeconds = limits.TimeoutSeconds, MaxRetries = limits.MaxRetries, IdempotencyMode = limits.IdempotencyMode }
                : value).ToArray();
            ValidateRoleOperations(operations, scope, current.MaterializationMode);
            await UpsertRoleOperationsAsync(role, operations.Where(value => edits.ContainsKey(value.OperationType)).ToArray(), scope, ct, replaceAll: false);
            entity = role;
            destinations = TechnicalCatalogNotice.RoleDestinations(current);
        }
        else if (request.EntityType == nameof(TechnicalPermission))
        {
            var permission = await _db.TechnicalPermissions.SingleAsync(value => value.Id == request.EntityId, ct);
            var current = await GetTechnicalPermissionByInternalIdAsync(permission.Id, ct)
                ?? throw new ResourceVersionConflictException("El Permiso Técnico ya no está disponible.");
            var scope = await ValidateOperationTargetAsync(permission, current.InternalConnectorId,
                current.InternalBusinessApplicationId, current.InternalTechnicalAccessResourceId,
                PermissionOperationDefinitions(current.Operations), ct);
            var operations = current.Operations.Select(value => edits.TryGetValue(value.OperationType, out var limits)
                ? value with { TimeoutSeconds = limits.TimeoutSeconds, MaxRetries = limits.MaxRetries, IdempotencyMode = limits.IdempotencyMode }
                : value).ToArray();
            ValidateOperations(operations, scope);
            await UpsertOperationsAsync(permission, operations.Where(value => edits.ContainsKey(value.OperationType)).ToArray(), ct, replaceAll: false);
            entity = permission;
            destinations = [(current.BusinessApplicationId, current.ConnectorId)];
        }
        else throw new InvalidOperationException("La ficha no corresponde a un Rol o Permiso Técnico.");
        entity.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteOperationReasonAsync("UpdateTechnicalOperationLimits", request.EntityType, entity.PublicId, before, after,
            change.OperationReason.Reason, change.OperationReason.Context, ct,
            module: "Catálogo funcional", category: "Configuración técnica",
            severity: entity is TechnicalPermission permissionEntry && IsCritical(permissionEntry.Criticality) ? "Warning" : "Information",
            eventType: entity is TechnicalPermission ? "TechnicalPermissionModelChanged" : "TechnicalRoleModelChanged");
        await FormalCatalogNotice.CaptureAsync(_db, entity, [request.OperationType], [], ct,
            contextualRecipients: await TechnicalCatalogNotice.RecipientsAsync(_db, destinations, ct),
            beforeValues: before, request: request, afterValues: after);
        return SerializeOperations(after);

        async Task<string> ValidateOperationTargetAsync(PublicEntity row, long connectorId, long applicationId, long resourceId,
            OperationDefinition[] operations, CancellationToken token)
        {
            change.RequireVersion(row.RowVersion);
            var authority = await ReadOperationAuthorityAsync(connectorId, applicationId, resourceId, token);
            if (stored != SerializeOperations(authority) || SerializeOperations(OperationSnapshotFor(operations, edits.Keys)) != SerializeOperations(before)
                || edits.Keys.Any(key => !operations.Any(value => value.OperationType == key && value.AllowsLimits)))
                throw new ResourceVersionConflictException("Cambió la configuración de operaciones o su destino técnico.");
            if (await PendingDeletionTaskIdAsync(request.EntityType, row.Id, token) is not null)
                throw new ResourceVersionConflictException("El acceso técnico tiene una eliminación pendiente.");
            await RequireNoRunningOperationsAsync(connectorId, authority.InternalConnectionId, token);
            await ResolveTechnicalAccessScopeAsync(applicationId, connectorId, token);
            return await _db.TechnicalConnections.Where(value => value.Id == authority.InternalConnectionId)
                .Select(value => value.Type).SingleAsync(token);
        }
    }

    private async Task<OperationAuthority> ReadOperationAuthorityAsync(long connectorId, long applicationId, long resourceId, CancellationToken ct)
    {
        var value = await (from link in _db.BusinessApplicationConnectors.AsNoTracking()
                           from resource in _db.TechnicalAccessResources.AsNoTracking()
                           where link.ConnectorId == connectorId && link.BusinessApplicationId == applicationId
                               && resource.Id == resourceId && resource.TechnicalConnectionId == link.Connector.TechnicalConnectionId
                           select new { ApplicationId = link.BusinessApplication.PublicId, ConnectorId = link.Connector.PublicId,
                               ResourceId = resource.PublicId, link.Connector.TechnicalConnectionId, ConnectorVersion = link.Connector.RowVersion,
                               ConnectionVersion = link.Connector.TechnicalConnection.RowVersion, LinkVersion = link.RowVersion,
                               ResourceVersion = resource.RowVersion }).SingleOrDefaultAsync(ct)
            ?? throw new ResourceVersionConflictException("El destino del acceso técnico ya no está disponible.");
        return new(value.ApplicationId, value.ConnectorId, value.ResourceId, value.TechnicalConnectionId,
            Convert.ToBase64String(value.ConnectorVersion), Convert.ToBase64String(value.ConnectionVersion),
            Convert.ToBase64String(value.LinkVersion), Convert.ToBase64String(value.ResourceVersion));
    }

    private async Task RequireNoRunningOperationsAsync(long connectorId, long connectionId, CancellationToken ct)
    {
        if (await ConnectorConfigurationMaintenance.HasRunningWorkAsync(_db, connectionId, connectorId, ct))
            throw new ResourceVersionConflictException(ConnectorConfigurationMaintenance.RunningWorkMessage);
    }

    private static bool SameOperationAuthority(OperationDefinition[] before, OperationDefinition[] after) =>
        before.Select(value => value with { Limits = null }).SequenceEqual(after.Select(value => value with { Limits = null }));

    private static OperationSnapshot OperationSnapshotFor(OperationDefinition[] operations, IEnumerable<string> keys)
    {
        var selected = keys.ToHashSet(StringComparer.Ordinal);
        var authority = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(
            SerializeOperations(operations.Select(value => value with { Limits = null })));
        return new(authority, operations.Where(value => selected.Contains(value.OperationType)).Select(value => value.Limits!).ToArray());
    }

    private static OperationLimits NormalizeLimits(OperationLimits value)
    {
        if (value.TimeoutSeconds is < 5 or > 3600 || value.MaxRetries is < 0 or > 10)
            throw new InvalidOperationException("Los parámetros de tiempo o reintento no están dentro de los límites admitidos.");
        var idempotency = ConnectorOperationConfigurationService.NormalizeIdempotencyMode(value.IdempotencyMode);
        ConnectorOperationConfigurationService.ValidateRetryConfiguration(value.MaxRetries ?? 0, idempotency);
        return value with { IdempotencyMode = idempotency };
    }

    private static string SerializeOperations<T>(T value) => JsonSerializer.Serialize(value, LocalOperationsJson);
}
