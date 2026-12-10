using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccessGovernancePolicyCatalogItemDto(
    Guid TargetId,
    string Code,
    string Name,
    Guid? BusinessApplicationId,
    Guid? ConnectorId,
    Guid? TechnicalPlatformId,
    string ConnectorType,
    string TechnicalAction
);
