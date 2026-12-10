using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

internal static class SynchronizationAccessEvidence
{
    internal static async Task<bool> AuthorizesUnlinkedScopeTargetAsync(SataxisDbContext db,
        long originId, long personId, IReadOnlyCollection<long> accountIds, long connectorId, long applicationId,
        long? roleId, long? permissionId, CancellationToken ct)
    {
        if (accountIds.Count != 1) return false;
        var accountId = accountIds.Single();
        var queries = await (from link in db.AccessRemediationTaskOrigins.AsNoTracking().IgnoreQueryFilters()
            join query in db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters() on link.AccessRemediationTaskId equals query.Id
            where !link.IsDeleted && link.ExecutionQueueItemId == originId && !query.IsDeleted
                && query.RemediationType == "GovernedApplicationConnectorAccountRecipientSynchronization"
                && query.PersonId == personId && query.AccountId == accountId && query.ConnectorId == connectorId
                && query.BusinessApplicationId == applicationId && query.ApplicationConnectorAccountRecipientId == null
                && query.Status == AccessRemediationStatuses.Verified
            select query).ToArrayAsync(ct);
        if (queries.Length != 1) return false;
        var observation = await ReadAsync(db, queries[0], roleId, permissionId, ct);
        return observation.Valid && observation.Present;
    }

    internal static async Task<bool> AuthorizesRevocationAsync(
        SataxisDbContext db, AccessRemediationTask task, CancellationToken ct)
    {
        if (task.RemediationType is not ("GovernedRoleRevoke" or "GovernedPermissionRevoke")
            || task.ApplicationConnectorAccountRecipientId.HasValue
            || task.TechnicalRoleId.HasValue == task.TechnicalPermissionId.HasValue)
            return false;
        var authority = await ExplicitAccessSynchronizationAuthority.FindAsync(db, task, ct);
        if (authority is null || !authority.Value.Scope.AllowsPhysicalOperation(
                task.AccountId!.Value, task.TechnicalRoleId, task.TechnicalPermissionId, "Revoke"))
            return false;
        var originId = authority.Value.OriginId;
        var queries = await (from origin in db.AccessRemediationTaskOrigins.AsNoTracking().IgnoreQueryFilters()
            join query in db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters() on origin.AccessRemediationTaskId equals query.Id
            where !origin.IsDeleted && origin.ExecutionQueueItemId == originId && !query.IsDeleted
                && query.RemediationType == "GovernedApplicationConnectorAccountRecipientSynchronization"
                && query.Status == AccessRemediationStatuses.Verified && !query.IsDryRunOnly
                && query.PersonId == task.PersonId && query.AccountId == task.AccountId
                && query.AccountTechnicalConnectionId == task.AccountTechnicalConnectionId
                && query.ConnectorId == task.ConnectorId && query.BusinessApplicationId == task.BusinessApplicationId
                && query.ApplicationConnectorAccountRecipientId == null
            select query).ToArrayAsync(ct);
        if (queries.Length != 1) return false;
        var observed = await ReadAsync(db, queries[0], task.TechnicalRoleId, task.TechnicalPermissionId, ct,
            requiredOdbcDestination: OdbcOperationDestination.ReadFingerprint(task.EffectiveOperationSnapshotJson));
        return observed.Valid && observed.Present;
    }

    internal static async Task<(bool Valid, bool Present, string Error)> ReadAsync(
        SataxisDbContext db, AccessRemediationTask query, long? roleId, long? permissionId,
        CancellationToken ct, bool allowRunningQuery = false, string? requiredOdbcDestination = null)
    {
        if (roleId.HasValue == permissionId.HasValue || query.IsDryRunOnly
            || query.RemediationType != "GovernedApplicationConnectorAccountRecipientSynchronization"
            || query.Status != AccessRemediationStatuses.Verified
                && !(allowRunningQuery && query.Status == AccessRemediationStatuses.Running))
            return (false, false, "El estado o el destino de la consulta no permite utilizar su evidencia.");
        var authority = await ExplicitAccessSynchronizationAuthority.FindAsync(db, query, ct);
        if (authority is null || !authority.Value.Scope.AllowsPhysicalOperation(
                query.AccountId!.Value, roleId, permissionId, "Revoke"))
            return (false, false, "El alcance de la solicitud ya no autoriza este destino.");
        var evidence = await db.PlatformAccessChangeEvidence.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.AccessRemediationTaskId == query.Id
                && x.Operation == TechnicalPermissionOperationTypes.Query
                && x.PersonId == query.PersonId && x.AccountId == query.AccountId
                && x.ConnectorId == query.ConnectorId && x.TechnicalRoleId == roleId
                && x.TechnicalPermissionId == permissionId)
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (evidence is null) return (false, false, "No se encontró evidencia de consulta para este acceso.");
        var relation = await db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == query.AccountTechnicalConnectionId, ct);
        if (relation is null || relation.ResolutionStatus is not
            (AccountTechnicalConnectionResolutionStatuses.Verified or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified)
            || string.IsNullOrWhiteSpace(relation.ExternalAccountId))
            return (false, false, "La identidad externa de la Cuenta no está verificada.");
        var resourceId = permissionId.HasValue
            ? await db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.Id == permissionId && x.ConnectorId == query.ConnectorId
                    && x.BusinessApplicationId == query.BusinessApplicationId)
                .Select(x => (long?)x.TechnicalAccessResourceId).SingleOrDefaultAsync(ct)
            : await db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.Id == roleId && x.ConnectorId == query.ConnectorId
                    && x.BusinessApplicationId == query.BusinessApplicationId
                    && x.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement)
                .Select(x => x.TechnicalAccessResourceId).SingleOrDefaultAsync(ct);
        if (!resourceId.HasValue) return (false, false, "El acceso ya no referencia un Recurso Técnico válido.");
        var resource = await db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == resourceId
                && x.TechnicalConnectionId == authority.Value.Target.TechnicalConnectionId, ct);
        if (resource is null) return (false, false, "El Recurso Técnico no existe o ya no pertenece a la Conexión de la solicitud.");
        try
        {
            using var verification = JsonDocument.Parse(evidence.VerificationJson);
            using var result = JsonDocument.Parse(evidence.ResultJson);
            using var request = JsonDocument.Parse(evidence.RequestJson);
            if (!verification.RootElement.GetProperty("Verified").GetBoolean()
                || !result.RootElement.GetProperty("Executed").GetBoolean()
                    && !(result.RootElement.TryGetProperty("ObservationPerformed", out var performed) && performed.GetBoolean()))
                return (false, false, "La consulta no terminó ejecutada y verificada.");
            var identity = request.RootElement.GetProperty("account");
            var observedResource = request.RootElement.GetProperty("technicalAccessResource");
            bool SameResourceValue(string name, string? current) => string.Equals(
                observedResource.GetProperty(name).GetString() ?? "", current ?? "", StringComparison.Ordinal);
            if (!string.Equals(identity.GetProperty("externalAccountId").GetString(), relation.ExternalAccountId, StringComparison.Ordinal)
                || !string.Equals(identity.GetProperty("externalAccountIdType").GetString() ?? "", relation.ExternalAccountIdType ?? "", StringComparison.Ordinal)
                || !string.Equals(identity.GetProperty("externalAccountScope").GetString() ?? "", relation.ExternalScope ?? "", StringComparison.Ordinal))
                return (false, false, "La identidad externa de la Cuenta cambió respecto de la consulta.");
            if (observedResource.GetProperty("id").GetInt64() != resourceId.Value
                || !SameResourceValue("externalReference", resource.ExternalReference)
                || !SameResourceValue("externalReferenceType", resource.ExternalReferenceType)
                || !SameResourceValue("externalScope", resource.ExternalScope)
                || !SameResourceValue("resourcePath", resource.ResourcePath))
                return (false, false, "La definición o el ámbito del Recurso Técnico cambió respecto de la consulta.");
            if (!SameResourceValue("resolvedExternalReference", resource.ResolvedExternalReference)
                || !SameResourceValue("resolvedExternalReferenceType", resource.ResolvedExternalReferenceType)
                || !SameResourceValue("resolvedResourcePath", resource.ResolvedResourcePath))
                return (false, false, "La identidad física resuelta del Recurso Técnico no coincide con la conservada en la consulta.");
            var structured = result.RootElement.GetProperty("StructuredOutputJson").GetString() ?? "";
            if (!AccessImpactService.TryReadObservedPermissionState(structured, out var present, out _))
                return (false, false, "La consulta no informó un estado de acceso interpretable.");
            using var state = JsonDocument.Parse(structured);
            if (requiredOdbcDestination is not null
                && (!state.RootElement.TryGetProperty("odbcDestinationFingerprint", out var destination)
                    || destination.GetString() != requiredOdbcDestination))
                return (false, false, "El destino ODBC consultado cambió antes de preparar la revocación.");
            if (present && (state.RootElement.TryGetProperty("isDirectMember", out var direct)
                    && direct.ValueKind == JsonValueKind.False
                || state.RootElement.TryGetProperty("isInherited", out var inherited)
                    && inherited.ValueKind == JsonValueKind.True))
                return (false, false, "El acceso observado es heredado o no tiene una pertenencia directa revocable.");
            if (!present) return (true, false, "");
            if (!ObservedAccessRevocationAuthority.MatchesPhysicalReference(resource, evidence.Target))
                return (false, true, "El destino físico de la consulta no coincide con el Recurso Técnico.");
            var exclusive = await ObservedAccessRevocationAuthority.HasExclusivePhysicalTargetAsync(db, resource,
                roleId, permissionId, ct);
            return (exclusive, true, exclusive ? "" : "El destino físico tiene referencias compartidas con otro acceso del catálogo.");
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return (false, false, "La evidencia de la consulta está incompleta o tiene un formato inválido.");
        }
    }
}
