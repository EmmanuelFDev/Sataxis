using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

internal sealed record TechnicalRolePackageIssue(
    string Message,
    (Guid BusinessApplicationId, Guid ConnectorId)? UnavailableRecipient = null);

/// <summary>
/// Comprueba todos los destinos de la resolución antes de permitir sus efectos externos.
/// Sólo lee configuración e identidades; no crea Cuentas ni amplía los candidatos del cambio.
/// </summary>
internal sealed partial class TechnicalRolePackagePreflightService(SataxisDbContext db)
{
    public async Task<IReadOnlyList<TechnicalRolePackageIssue>> ValidateAsync(long personId, TechnicalRoleResolution resolution,
        bool requireVerifiedIdentity, CancellationToken cancellationToken, IReadOnlyCollection<long>? accountIds = null,
        long? explicitSynchronizationOriginId = null, PolicyAccessReconciliationScope? preparedScope = null)
    {
        var roleIds = resolution.Targets.Where(target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole)
            .Select(target => target.TargetId).Distinct().ToArray();
        var permissionIds = resolution.Targets.Where(target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission)
            .Select(target => target.TargetId).Distinct().ToArray();
        var roles = await db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(role => roleIds.Contains(role.Id)).ToDictionaryAsync(role => role.Id, cancellationToken);
        var permissions = await db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(permission => permissionIds.Contains(permission.Id)).ToDictionaryAsync(permission => permission.Id, cancellationToken);
        var connectorIds = roles.Values.Select(role => role.ConnectorId).OfType<long>()
            .Concat(permissions.Values.Select(permission => permission.ConnectorId)).Distinct().ToArray();
        var connectors = await db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Include(connector => connector.TechnicalConnection).ThenInclude(connection => connection.TechnicalPlatform)
            .Where(connector => connectorIds.Contains(connector.Id)).ToDictionaryAsync(connector => connector.Id, cancellationToken);
        var applicationIds = roles.Values.Select(role => role.BusinessApplicationId).OfType<long>()
            .Concat(permissions.Values.Select(permission => permission.BusinessApplicationId)).Distinct().ToArray();
        var applications = await db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(application => applicationIds.Contains(application.Id)).ToDictionaryAsync(application => application.Id, cancellationToken);
        var resourceIds = roles.Values.Select(role => role.TechnicalAccessResourceId).OfType<long>()
            .Concat(permissions.Values.Select(permission => permission.TechnicalAccessResourceId)).Distinct().ToArray();
        var resources = await db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            .Where(resource => resourceIds.Contains(resource.Id)).ToDictionaryAsync(resource => resource.Id, cancellationToken);
        var associations = await db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
            .Where(association => !association.IsDeleted && applicationIds.Contains(association.BusinessApplicationId)
                && connectorIds.Contains(association.ConnectorId)).ToListAsync(cancellationToken);
        var associationIds = associations.Select(association => association.Id).ToArray();
        var recipients = await (from recipient in db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            join identity in db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters() on recipient.AccountTechnicalConnectionId equals identity.Id
            join account in db.Accounts.AsNoTracking().IgnoreQueryFilters() on identity.AccountId equals account.Id
            where !recipient.IsDeleted && recipient.PersonId == personId && associationIds.Contains(recipient.BusinessApplicationConnectorId)
            select new { Recipient = recipient, Identity = identity, Account = account }).ToListAsync(cancellationToken);
        var roleOperations = await db.TechnicalRoleOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(operation => !operation.IsDeleted && operation.Status == "Active" && roleIds.Contains(operation.TechnicalRoleId))
            .ToListAsync(cancellationToken);
        var permissionOperations = await db.TechnicalPermissionOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(operation => !operation.IsDeleted && operation.Status == "Active" && permissionIds.Contains(operation.TechnicalPermissionId))
            .ToListAsync(cancellationToken);
        var connectorOperations = await db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(operation => !operation.IsDeleted && connectorIds.Contains(operation.ConnectorId)).ToListAsync(cancellationToken);
        var issues = new HashSet<TechnicalRolePackageIssue>();
        var checkedDestinations = new HashSet<(long, long)>();
        var granting = resolution.OperationType == TechnicalPermissionOperationTypes.Grant;
        foreach (var target in resolution.Targets)
        {
            var role = target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole ? roles.GetValueOrDefault(target.TargetId) : null;
            var permission = target.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission ? permissions.GetValueOrDefault(target.TargetId) : null;
            var applicationId = role?.BusinessApplicationId ?? permission?.BusinessApplicationId;
            var connectorId = role?.ConnectorId ?? permission?.ConnectorId;
            var name = role?.Name ?? permission?.Name ?? "Acceso sin definición";
            if (applicationId is not long appId || connectorId is not long connId
                || role?.IsDeleted == true || permission?.IsDeleted == true
                || !applications.TryGetValue(appId, out var application) || application.IsDeleted
                || !connectors.TryGetValue(connId, out var connector) || connector.IsDeleted
                || connector.TechnicalConnection.IsDeleted
                || connector.TechnicalConnection.TechnicalPlatform is not { IsDeleted: false } platform)
            {
                issues.Add(new($"El destino de {name} no está disponible."));
                continue;
            }
            if (granting && (!IsActive(role?.Status ?? permission!.Status) || !IsActive(application.Status)
                || !IsActive(connector.Status) || !IsActive(connector.TechnicalConnection.Status)
                || !IsActive(platform.Status)))
                issues.Add(new($"El destino de {name} no está activo."));
            var resourceId = role?.TechnicalAccessResourceId ?? permission?.TechnicalAccessResourceId;
            if (resourceId is not long targetResourceId || !resources.TryGetValue(targetResourceId, out var resource)
                || resource.IsDeleted || resource.TechnicalConnectionId != connector.TechnicalConnectionId
                || resource.BusinessApplicationId.HasValue && resource.BusinessApplicationId != appId)
                issues.Add(new($"El recurso de {name} no está disponible en su Aplicación y Conexión Técnica."));
            var observedSynchronizationTarget = !granting && explicitSynchronizationOriginId.HasValue
                && accountIds is not null
                && await SynchronizationAccessEvidence.AuthorizesUnlinkedScopeTargetAsync(db,
                    explicitSynchronizationOriginId.Value, personId, accountIds, connId, appId,
                    role?.Id, permission?.Id, cancellationToken);
            if (!observedSynchronizationTarget && (granting && preparedScope?.PreparedAccounts.Count > 0
                || checkedDestinations.Add((appId, connId))))
            {
                var association = associations.SingleOrDefault(item => item.BusinessApplicationId == appId && item.ConnectorId == connId);
                var selected = recipients.Where(item => item.Recipient.BusinessApplicationConnectorId == association?.Id).ToArray();
                var recipient = (application.PublicId, connector.PublicId);
                if (association is null || selected.Length != 1)
                    issues.Add(new($"No se pudo determinar una única Cuenta receptora para {application.Name} / {connector.Name}.", recipient));
                else
                {
                    var receiver = selected[0];
                    if (receiver.Identity.IsDeleted || receiver.Account.IsDeleted || receiver.Account.PersonId != personId
                        || receiver.Identity.ConnectorId != connId || receiver.Identity.TechnicalConnectionId != connector.TechnicalConnectionId
                        || receiver.Account.TechnicalPlatformId != connector.TechnicalConnection.TechnicalPlatformId
                        || accountIds is not null && !accountIds.Contains(receiver.Account.Id)
                            && !(granting && preparedScope?.AllowsPreparedRecipient(receiver.Account.Id, association.Id, receiver.Recipient.Id) == true
                                && preparedScope.AllowsPhysicalOperation(receiver.Account.Id, role?.Id, permission?.Id,
                                    TechnicalPermissionOperationTypes.Grant, receiver.Recipient.Id))
                        || !IsActive(receiver.Recipient.Status) || granting && !IsActive(receiver.Account.Status))
                        issues.Add(new($"La Cuenta receptora de {application.Name} / {connector.Name} no está operable.", recipient));
                    else if (requireVerifiedIdentity
                        && (receiver.Identity.ResolutionStatus is not (AccountTechnicalConnectionResolutionStatuses.Verified
                            or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified)
                            || string.IsNullOrWhiteSpace(receiver.Identity.ExternalAccountId)))
                        issues.Add(new($"La identidad externa de {application.Name} / {connector.Name} todavía no está verificada.", recipient));
                }
            }

            var ownConnectorOperations = connectorOperations.Where(operation => operation.ConnectorId == connId).ToArray();
            AccessImpactService.TechnicalAccessRuntimeCommand? Command(string operation) => role is not null
                ? AccessImpactService.BuildRuntimeCommand(role, roleOperations.Where(item => item.TechnicalRoleId == role.Id).ToArray(), operation, connector, ownConnectorOperations)
                : AccessImpactService.BuildRuntimeCommand(permission!, permissionOperations.Where(item => item.TechnicalPermissionId == permission!.Id).ToArray(), operation, connector, ownConnectorOperations);
            // El despacho manual conserva una operación definida; Unavailable no es una vía manual.
            var manual = !connector.SupportsRemediation || connector.ReadOnlyMode;
            var requiredOperations = !manual && AccessImpactService.RequiresIndependentPermissionVerification(connector)
                ? new[] { resolution.OperationType, TechnicalPermissionOperationTypes.Query, TechnicalPermissionOperationTypes.Verify }
                : new[] { resolution.OperationType };
            foreach (var operation in requiredOperations.Distinct())
            {
                var command = Command(operation);
                if (command is null || command.ExecutionMode != TechnicalPermissionExecutionModes.Automatic
                    || !manual && !AccessImpactService.HasProductivePermissionImplementation(connector, command, operation))
                    issues.Add(new($"La operación {OperationLabel(operation)} de {name} no está disponible."));
            }
        }
        return issues.OrderBy(issue => issue.Message, StringComparer.Ordinal).ToArray();
    }

    private static bool IsActive(string status) => string.IsNullOrWhiteSpace(status)
        || status.Equals("Active", StringComparison.OrdinalIgnoreCase) || status.Equals("Activo", StringComparison.OrdinalIgnoreCase);

    private static string OperationLabel(string operation) => operation switch
    {
        TechnicalPermissionOperationTypes.Grant => "Asignar",
        TechnicalPermissionOperationTypes.Revoke => "Revocar",
        TechnicalPermissionOperationTypes.Query => "Consultar",
        TechnicalPermissionOperationTypes.Verify => "Verificar",
        _ => "Revertir"
    };
}
