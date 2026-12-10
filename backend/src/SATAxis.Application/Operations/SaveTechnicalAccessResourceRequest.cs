namespace SATAxis.Application.Operations;

public sealed record SaveTechnicalAccessResourceRequest(
    Guid TechnicalConnectionId,
    Guid? BusinessApplicationId,
    Guid? ParentTechnicalAccessResourceId,
    string Code,
    string ResourceType,
    string ExternalReference,
    string ExternalReferenceType,
    string? ExternalScope,
    string? ResourcePath
);
