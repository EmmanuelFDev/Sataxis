namespace SATAxis.Application.Operations;

public sealed record ApplicationConnectorAccountRecipientExpectedAccessItem(
    Guid TechnicalPlatformId,
    string TechnicalPlatformName,
    Guid BusinessApplicationId,
    string ApplicationName,
    Guid ConnectorId,
    string ConnectorCode,
    string ConnectorName,
    IReadOnlyList<ApplicationConnectorAccountRecipientTechnicalAccessItem> Access
);
