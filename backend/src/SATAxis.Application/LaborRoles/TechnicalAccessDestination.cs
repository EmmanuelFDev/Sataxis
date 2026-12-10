namespace SATAxis.Application.LaborRoles;

public sealed record TechnicalAccessDestination(
    Guid BusinessApplicationId,
    string ApplicationName,
    Guid ConnectorId,
    string ConnectorName,
    Guid TechnicalPlatformId,
    string TechnicalPlatformName);
