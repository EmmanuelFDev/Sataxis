using System.Text.Json.Serialization;

namespace SATAxis.Application.LaborRoles;

public sealed record TechnicalAccessScope(
    long TechnicalPlatformId,
    long BusinessApplicationId,
    long ConnectorId,
    long TechnicalConnectionId
);
