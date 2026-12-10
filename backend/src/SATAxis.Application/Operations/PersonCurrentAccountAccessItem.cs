namespace SATAxis.Application.Operations;

public sealed record PersonCurrentAccountAccessItem(
    Guid AccountId,
    string AccountName,
    Guid BusinessApplicationId,
    string ApplicationName,
    Guid ConnectorId,
    string ConnectorName,
    string AccessType,
    Guid AccessId,
    string Classification
);
