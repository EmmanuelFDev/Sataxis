using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

internal static class CertificationDiscoveryPlatformResolver
{
    internal static CertificationHierarchyTechnicalApplication? Resolve(
        CertificationItem item,
        IReadOnlyList<CertificationHierarchyTechnicalApplication> scopeApplications)
    {
        if (item.AccessKind != CertificationAccessKinds.AccountDiscovery
            || item.TechnicalPlatformId.HasValue
            || !item.BusinessApplicationId.HasValue)
        {
            return null;
        }

        var keyParts = item.CanonicalAccessKey.Split('|');
        if (keyParts.Length != 4
            || keyParts[0] != CertificationAccessKinds.AccountDiscovery
            || !Guid.TryParse(keyParts[2], out var connectorId))
        {
            return null;
        }

        var platforms = scopeApplications
            .Where(application => application.BusinessApplicationId == item.BusinessApplicationId.Value
                && application.TechnicalPlatformId.HasValue
                && application.ConnectorIds?.Contains(connectorId) == true)
            .GroupBy(application => application.TechnicalPlatformId)
            .ToArray();
        return platforms.Length == 1 ? platforms[0].First() : null;
    }
}
