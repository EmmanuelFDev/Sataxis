using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessImpactService
{
    private async Task<PlatformExecutionResult> ExecuteNativeSqlAsync(Connector connector, TechnicalRole? role,
        TechnicalPermission? permission, TechnicalAccessRuntimeCommand? command, string connectionString,
        string operation, Dictionary<string, string> payload, CancellationToken token,
        Func<CancellationToken, Task>? beforeMutation = null)
    {
        var resourceId = permission?.TechnicalAccessResourceId ?? role?.TechnicalAccessResourceId;
        var resource = await _db.TechnicalAccessResources.SingleOrDefaultAsync(value => value.Id == resourceId && !value.IsDeleted, token);
        if (resource is null || resource.TechnicalConnectionId != connector.TechnicalConnectionId)
            return PlatformExecutionResult.Failed("El acceso SQL requiere un Recurso de la misma Conexión.");
        var mechanism = ConnectorAccessMechanisms.Resolve(connector, permission?.AccessMechanismId ?? role?.AccessMechanismId, permission?.Action ?? role?.Action)?.Kind ?? permission?.Action ?? role?.Action
            ?? throw new InvalidOperationException("El acceso SQL no tiene un tipo de acceso definido.");
        var database = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString).InitialCatalog;
        if (!string.IsNullOrEmpty(resource.ExternalScope) && !SqlResourceScopeMatchesDatabase(resource.ExternalScope, database))
            return PlatformExecutionResult.Failed("El Recurso SQL pertenece a otra base de datos.");
        var target = new SqlNativeAccessTarget(mechanism, resource.ExternalReference, permission?.AccessRight ?? role?.AccessRight ?? "",
            payload.GetValueOrDefault("resolvedAccountName") ?? "", payload.GetValueOrDefault("externalAccountId") ?? "",
            string.IsNullOrEmpty(resource.ResolvedExternalReference) ? null : resource.ResolvedExternalReference);
        return await SqlNativeAccessExecutor.ExecuteAsync(connectionString, target, operation, payload,
            Math.Clamp(command?.TimeoutSeconds ?? 60, 5, 3600), () => MarkExternalMutationStarted(payload), async observed =>
            {
                if (string.IsNullOrEmpty(resource.ResolvedExternalReference))
                    await TechnicalAccessResourceIdentityPersistence.PersistAsync(_db, resource,
                        observed.ResourceIdentity, mechanism, observed.ResourceName, token);
                payload["resolvedResourceExternalReference"] = observed.ResourceIdentity;
                payload["resolvedResourceExternalReferenceType"] = mechanism;
                payload["resolvedResourcePath"] = observed.ResourceName;
            }, token, command, beforeMutation);
    }
}
