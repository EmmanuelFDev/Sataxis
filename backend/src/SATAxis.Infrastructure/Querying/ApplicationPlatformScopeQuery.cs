using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure;

internal static class ApplicationPlatformScopeQuery
{
    public static IQueryable<ApplicationPlatformScope> From(IQueryable<BusinessApplicationConnector> links)
        => links.Where(link => !link.IsDeleted
                && !link.Connector!.IsDeleted
                && !link.Connector.TechnicalConnection.IsDeleted
                && !link.Connector.TechnicalConnection.TechnicalPlatform!.IsDeleted)
            .Select(link => new ApplicationPlatformScope
            {
                BusinessApplicationId = link.BusinessApplicationId,
                TechnicalPlatformId = link.Connector!.TechnicalConnection.TechnicalPlatformId
            })
            .Distinct();
}
