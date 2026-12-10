using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class TechnicalRoleGraphResolutionService
{
    private async Task ValidateReferencedScopesAsync(IReadOnlySet<long> affectedRoleIds,
        IReadOnlyDictionary<long, TechnicalRole> roles,
        IReadOnlyDictionary<long, IReadOnlySet<(long ApplicationId, long ConnectorId)>> destinations,
        CancellationToken cancellationToken)
    {
        var rules = await db.SoDRules.AsNoTracking().IgnoreQueryFilters()
            .Where(rule => !rule.IsDeleted && (rule.BusinessApplicationId.HasValue || rule.TechnicalPlatformId.HasValue)
                && (rule.FirstTechnicalRoleId.HasValue && affectedRoleIds.Contains(rule.FirstTechnicalRoleId.Value)
                    || rule.SecondTechnicalRoleId.HasValue && affectedRoleIds.Contains(rule.SecondTechnicalRoleId.Value)))
            .ToArrayAsync(cancellationToken);
        var policies = await db.AccessGovernancePolicies.AsNoTracking().IgnoreQueryFilters()
            .Where(policy => !policy.IsDeleted && policy.TechnicalRoleId.HasValue && affectedRoleIds.Contains(policy.TechnicalRoleId.Value))
            .ToArrayAsync(cancellationToken);
        if (rules.Length == 0 && policies.Length == 0) return;
        var connectorIds = affectedRoleIds.Where(destinations.ContainsKey).SelectMany(id => destinations[id])
            .Select(destination => destination.ConnectorId)
            .Concat(affectedRoleIds.Where(roles.ContainsKey).Select(id => roles[id].ConnectorId).OfType<long>()).Distinct().ToArray();
        var connectors = await db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(connector => !connector.IsDeleted && connectorIds.Contains(connector.Id))
            .Select(connector => new { connector.Id, connector.TechnicalConnection.TechnicalPlatformId, connector.TechnicalConnection.Type })
            .ToDictionaryAsync(connector => connector.Id, cancellationToken);
        foreach (var rule in rules)
        {
            foreach (var roleId in new[] { rule.FirstTechnicalRoleId, rule.SecondTechnicalRoleId }.OfType<long>().Where(affectedRoleIds.Contains))
            {
                if (!destinations.TryGetValue(roleId, out var scopes) || scopes.Count == 0 || scopes.Any(scope =>
                    rule.BusinessApplicationId.HasValue && rule.BusinessApplicationId != scope.ApplicationId
                    || !connectors.TryGetValue(scope.ConnectorId, out var connector)
                    || rule.TechnicalPlatformId.HasValue && rule.TechnicalPlatformId != connector.TechnicalPlatformId))
                    throw new InvalidOperationException($"La composición dejaría al Rol fuera del ámbito de la regla SoD {rule.Code}. Ajuste esa regla antes de cambiar el contenedor.");
            }
        }
        foreach (var policy in policies)
        {
            var role = roles[policy.TechnicalRoleId!.Value];
            var hasPhysicalScope = policy.BusinessApplicationId.HasValue || policy.ConnectorId.HasValue
                || policy.TechnicalPlatformId.HasValue || !string.IsNullOrWhiteSpace(policy.ConnectorType);
            var connector = role.ConnectorId.HasValue ? connectors.GetValueOrDefault(role.ConnectorId.Value) : null;
            if (hasPhysicalScope && (role.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer
                || connector is null
                || policy.BusinessApplicationId.HasValue && policy.BusinessApplicationId != role.BusinessApplicationId
                || policy.ConnectorId.HasValue && policy.ConnectorId != role.ConnectorId
                || policy.TechnicalPlatformId.HasValue && policy.TechnicalPlatformId != connector.TechnicalPlatformId
                || !string.IsNullOrWhiteSpace(policy.ConnectorType) && !string.Equals(policy.ConnectorType, connector.Type, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"El cambio dejaría al Rol fuera del ámbito de la política de gobierno {policy.Name}. Ajuste esa política antes de cambiar su representación o destino.");
        }
    }
}
