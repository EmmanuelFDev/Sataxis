using System.Text.Json;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccessChangeTaskApplicationService
{
    private async Task<PrepareEntityAccessChangeTaskRequest> WithFormalResourcePermissionsAsync(
        PrepareEntityAccessChangeTaskRequest command, CancellationToken ct)
    {
        if (_permissions is null || command.RequiredResourcePermissionKeys is not null
            || _currentSysUser.SysUserPublicId is null || command.InternalAdmissionOriginTaskIds is { Count: > 0 }) return command;

        var resource = command.EntityType switch
        {
            nameof(OrganizationUnit) or nameof(OrganizationUnitPosition) or nameof(OrganizationUnitPositionLaborRole) => nameof(OrganizationUnit),
            nameof(Person) or nameof(PersonOrganizationalAssignment) or nameof(PersonAdditionalLaborRoleAssignment)
                or nameof(PersonAgileRoleAssignment) => nameof(Person),
            nameof(LaborRole) => nameof(LaborRole),
            nameof(AgileTribe) or nameof(AgileSquad) or nameof(AgileChapter) or nameof(AgileGuild) => command.EntityType,
            nameof(AgileRole) or nameof(AgileStructureRoleConfiguration) => nameof(AgileRole),
            nameof(BusinessApplication) or nameof(BusinessApplicationConnector) => nameof(BusinessApplication),
            nameof(Account) or nameof(Connector) or nameof(TechnicalConnection)
                or nameof(TechnicalPlatform) or nameof(TechnicalRole) or nameof(TechnicalPermission) => command.EntityType,
            _ => null
        };
        if (resource is null) return command;
        var scopes = command.PolicyScopes ?? (command.OperationTypes ?? [command.OperationType])
            .Select(operation => new ModelChangePolicyScope(command.GovernanceEntityType ?? command.EntityType, operation)).ToArray();
        var resolved = command.EntityType == nameof(PersonAgileRoleAssignment)
            ? ModelBusinessActionScopes.Resolve(scopes, JsonSerializer.SerializeToElement(new
              {
                  operationVariant = command.OperationVariant,
                  beforeJson = command.BeforeJson,
                  afterJson = command.AfterJson
              }))
            : scopes.Select(scope => ModelBusinessActionScopes.Resolve(scope, command.OperationVariant)).ToArray();
        var actions = resolved
            .Where(scope => scope.EntityType == resource && ResourcePermissionCatalog.IsAssignable(ResourcePermissionCatalog.Key(resource, scope.OperationType)))
            .Select(scope => scope.OperationType).ToList();
        if (resource is nameof(TechnicalRole) or nameof(TechnicalPermission)
            && command.UpdateIntent?.ChangedProperties.Contains("operations", StringComparer.Ordinal) == true)
            actions.Add("ConfigureOperations");
        if (resource is nameof(AgileTribe) or nameof(AgileSquad))
        {
            var changed = command.UpdateIntent?.ChangedProperties;
            var hasValidityChange = changed?.Any(IsStructureValidityProperty) == true;
            if (command.OperationType == ExecutionOperationTypes.Create && command.AfterJson is { } afterJson)
            {
                using var values = JsonDocument.Parse(afterJson);
                hasValidityChange = values.RootElement.EnumerateObject().Any(property =>
                    IsStructureValidityProperty(property.Name) && property.Value.ValueKind != JsonValueKind.Null);
            }
            if (hasValidityChange)
            {
                actions.Add("UpdateValidity");
                if (changed?.All(property => IsStructureValidityProperty(property) || property == "status") == true)
                    actions.Remove(ExecutionOperationTypes.UpdateAttributes);
            }
        }
        if (actions.Count == 0) return command;

        var required = await CatalogResourcePermissions.RequireAsync(_permissions, resource, actions, ct);
        return command with { RequiredResourcePermissionKeys = required };
    }

    private static bool IsStructureValidityProperty(string property) =>
        property.Equals("validFrom", StringComparison.OrdinalIgnoreCase) || property.Equals("validTo", StringComparison.OrdinalIgnoreCase)
        || property.Equals("startDate", StringComparison.OrdinalIgnoreCase) || property.Equals("endDate", StringComparison.OrdinalIgnoreCase);
}
