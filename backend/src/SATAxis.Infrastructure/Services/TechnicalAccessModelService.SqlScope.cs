using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class TechnicalAccessModelService
{
    private async Task ValidateScopedSqlOperationsAsync(Guid connectorId, Guid? mechanismId,
        TechnicalAccessResourceDefinitionModel? resource, long? selectedResourceId,
        IReadOnlyList<TechnicalPermissionOperationModel>? permissions,
        IReadOnlyList<TechnicalRoleOperationModel>? roles, CancellationToken token)
    {
        var selectedResource = resource is null && selectedResourceId.HasValue
            ? await _db.TechnicalAccessResources.AsNoTracking().SingleAsync(value => value.Id == selectedResourceId, token)
            : null;
        var scope = resource?.ExternalScope ?? selectedResource?.ExternalScope;
        var referenceType = resource?.ExternalReferenceType ?? selectedResource?.ExternalReferenceType;
        var connector = await _db.Connectors.AsNoTracking().Include(value => value.TechnicalConnection)
            .SingleAsync(value => value.PublicId == connectorId && !value.IsDeleted, token);
        if (connector.TechnicalConnection.Type is not (TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.GenericOdbc)) return;
        var mechanism = ConnectorAccessMechanisms.Resolve(connector, mechanismId, referenceType);
        var tableApplication = mechanism?.Kind == "SqlEntitlementTable" && !string.IsNullOrWhiteSpace(mechanism.ApplicationColumn);
        if (!tableApplication && mechanism?.Kind != "SqlCustomCommand" && referenceType != "SqlCustomCommand") return;
        if (!tableApplication && string.IsNullOrWhiteSpace(scope) && !await _db.TechnicalAccessResources.AsNoTracking().AnyAsync(value =>
            value.TechnicalConnectionId == connector.TechnicalConnectionId && value.ExternalReferenceType == "SqlCustomCommand"
            && value.ExternalScope != null && value.ExternalScope != "", token)) return;
        var defaults = await _db.ConnectorOperationConfigurations.AsNoTracking()
            .Where(value => value.ConnectorId == connector.Id && !value.IsDeleted).ToArrayAsync(token);
        foreach (var type in RequiredPermissionOperationTypes)
        {
            var common = defaults.FirstOrDefault(value => value.OperationType == type);
            var permission = permissions?.FirstOrDefault(value => value.OperationType == type);
            var role = roles?.FirstOrDefault(value => value.OperationType == type);
            var effective = permissions is not null
                ? ConnectorOperationConfigurationService.Resolve(connector, common, new TechnicalPermissionOperation
                {
                    OperationType = type, ExecutionMode = permission?.ExecutionMode ?? TechnicalPermissionExecutionModes.InheritConnector,
                    CommandTemplate = permission?.CommandTemplate, Status = permission?.Status ?? "Active"
                }, mechanismId)
                : ConnectorOperationConfigurationService.Resolve(connector, common, role is null
                    ? new TechnicalRoleOperation { OperationType = type, ConfigurationSource = TechnicalRoleOperationConfigurationSources.Inherited }
                    : ToPreviewRoleOperation(0, role), mechanismId);
            if (effective.ExecutionMode == TechnicalPermissionExecutionModes.Unavailable || effective.Status != "Active") continue;
            if (tableApplication && string.IsNullOrWhiteSpace(effective.CommandTemplate)) continue;
            if (SqlAccessScopeCommandValidator.Validate(effective.CommandTemplate,
                tableApplication ? "@ExternalApplicationIdentifier" : "@ResourceExternalScope") is { } error)
                throw new InvalidOperationException($"{type}: {error}");
        }
    }
}
