namespace SATAxis.Application.Operations;

public sealed record AccountRecipientPreparationTarget(
    Guid TechnicalPlatformId,
    string TechnicalPlatformName,
    Guid BusinessApplicationId,
    string ApplicationName,
    Guid ConnectorId,
    string ConnectorCode,
    string ConnectorName);
