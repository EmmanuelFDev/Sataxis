using System.Text.Json.Serialization;

namespace SATAxis.Application.TechnicalAccess;

public sealed record TechnicalAccessResourceDefinitionModel(
    Guid? Id,
    string Code,
    string ResourceType,
    string? ExternalReference,
    string? ExternalReferenceType,
    string? ExternalScope,
    string? ResourcePath,
    bool Reused = false,
    string? ResolvedExternalReference = null,
    string? ResolvedExternalReferenceType = null,
    string? ResolvedResourcePath = null,
    bool Shared = false
)
{
    [JsonIgnore]
    public long? InternalId { get; init; }
}
