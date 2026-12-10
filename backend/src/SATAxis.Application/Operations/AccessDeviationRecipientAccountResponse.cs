namespace SATAxis.Application.Operations;

public sealed record AccessDeviationRecipientAccountResponse(Guid Id, Guid? PersonId, Guid TechnicalPlatformId, string Username, string Status,
    Guid ConnectorId, string ConnectorName, Guid TechnicalConnectionId, string TechnicalConnectionName, string? Domain);
