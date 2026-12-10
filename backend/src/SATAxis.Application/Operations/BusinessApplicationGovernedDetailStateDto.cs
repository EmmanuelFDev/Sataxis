namespace SATAxis.Application.Operations;

public sealed record BusinessApplicationGovernedDetailStateDto(
    Guid BusinessApplicationId,
    IReadOnlyList<GovernedEntityStateDto> ConnectorLinks,
    IReadOnlyList<GovernedEntityStateDto> TechnicalRoles,
    IReadOnlyList<GovernedEntityStateDto> TechnicalPermissions
);
