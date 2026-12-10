using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

/// <summary>Impide elegir comandos distintos para dos representaciones del mismo acceso SQL.</summary>
internal static class SqlAccessDefinitionConsistency
{
    internal static async Task<string?> FindConflictAsync(SataxisDbContext db, Connector connector,
        TechnicalRole? role, TechnicalPermission? permission, CancellationToken token)
    {
        var resourceId = permission?.TechnicalAccessResourceId ?? role?.TechnicalAccessResourceId;
        if (!resourceId.HasValue) return null;
        var resource = await db.TechnicalAccessResources.AsNoTracking().SingleAsync(x => x.Id == resourceId, token);
        var action = permission?.Action ?? role?.Action ?? "";
        var right = permission?.AccessRight ?? role?.AccessRight ?? "";
        // La misma referencia, tipo y ámbito dentro del mismo Conector identifican el destino.
        // Otros Conectores pueden apuntar a tablas distintas aunque compartan códigos de acceso.
        var resourceIds = await db.TechnicalAccessResources.AsNoTracking()
            .Where(x => x.TechnicalConnectionId == connector.TechnicalConnectionId
                && x.BusinessApplicationId == resource.BusinessApplicationId
                && (x.Id == resourceId || x.ExternalReference == resource.ExternalReference
                    && x.ExternalReferenceType == resource.ExternalReferenceType && x.ExternalScope == resource.ExternalScope))
            .Select(x => x.Id).ToArrayAsync(token);
        var permissions = await db.TechnicalPermissions.AsNoTracking()
            .Where(x => x.ConnectorId == connector.Id && x.Status == "Active" && x.Action == action
                && x.AccessRight == right && resourceIds.Contains(x.TechnicalAccessResourceId)).ToArrayAsync(token);
        var roles = await db.TechnicalRoles.AsNoTracking()
            .Where(x => x.ConnectorId == connector.Id && x.Status == "Active" && x.Action == action
                && x.AccessRight == right && x.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement
                && x.TechnicalAccessResourceId != null && resourceIds.Contains(x.TechnicalAccessResourceId.Value)).ToArrayAsync(token);
        var permissionIds = permissions.Select(x => x.Id).Append(permission?.Id ?? 0).ToArray();
        var roleIds = roles.Select(x => x.Id).Append(role?.Id ?? 0).ToArray();
        if (!permissions.Any(x => x.Id != permission?.Id) && !roles.Any(x => x.Id != role?.Id)) return null;
        var common = await db.ConnectorOperationConfigurations.AsNoTracking().Where(x => x.ConnectorId == connector.Id).ToArrayAsync(token);
        var permissionOperations = await db.TechnicalPermissionOperations.AsNoTracking()
            .Where(x => permissionIds.Contains(x.TechnicalPermissionId)).ToArrayAsync(token);
        var roleOperations = await db.TechnicalRoleOperations.AsNoTracking()
            .Where(x => roleIds.Contains(x.TechnicalRoleId)).ToArrayAsync(token);
        var expected = Signature(role, permission);
        return roles.Where(x => x.Id != role?.Id).Any(x => Signature(x, null) != expected)
            || permissions.Where(x => x.Id != permission?.Id).Any(x => Signature(null, x) != expected)
            ? "El mismo acceso SQL tiene configuraciones incompatibles en Roles o Permisos. Unificá sus operaciones o usá la configuración común del Conector. No se modificó el acceso."
            : null;

        string Signature(TechnicalRole? candidateRole, TechnicalPermission? candidatePermission) =>
            JsonSerializer.Serialize(new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" }.Select(type =>
            {
                var inherited = common.SingleOrDefault(x => x.OperationType == type);
                var effective = candidateRole is not null
                    ? ConnectorOperationConfigurationService.Resolve(connector, inherited,
                        roleOperations.SingleOrDefault(x => x.TechnicalRoleId == candidateRole.Id && x.OperationType == type)
                            ?? new TechnicalRoleOperation { OperationType = type, ConfigurationSource = "Inherited" }, candidateRole.AccessMechanismId)
                    : ConnectorOperationConfigurationService.Resolve(connector, inherited,
                        permissionOperations.SingleOrDefault(x => x.TechnicalPermissionId == candidatePermission!.Id && x.OperationType == type)
                            ?? new TechnicalPermissionOperation { OperationType = type, ExecutionMode = "InheritConnector" }, candidatePermission!.AccessMechanismId);
                return new { effective.OperationType, effective.ExecutionMode, effective.CommandTemplate,
                    effective.TimeoutSeconds, effective.MaxRetries, effective.IdempotencyMode };
            }));
    }
}
