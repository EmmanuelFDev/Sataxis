namespace SATAxis.Application.Operations;

public sealed record TechnicalAccessResourceResponse(
    Guid Id,
    string Code,
    Guid TechnicalConnectionId,
    Guid TechnicalPlatformId,
    Guid? BusinessApplicationId,
    Guid? ParentTechnicalAccessResourceId,
    string ResourceType,
    string ExternalReference,
    string ExternalReferenceType,
    string? ExternalScope,
    string? ResourcePath,
    string ResolvedExternalReference,
    string ResolvedExternalReferenceType,
    string? ResolvedResourcePath,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBy,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBy,
    bool IsDeleted,
    byte[] RowVersion
);
