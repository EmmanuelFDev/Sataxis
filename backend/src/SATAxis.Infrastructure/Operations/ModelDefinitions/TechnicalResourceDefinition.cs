using System.Text.Json.Serialization;
using SATAxis.Application.TechnicalAccess;

namespace SATAxis.Infrastructure.Operations.ModelDefinitions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record TechnicalResourceDefinition(
    [property: JsonRequired] string Code,
    [property: JsonRequired] string ResourceType,
    [property: JsonRequired] string? ExternalReference,
    [property: JsonRequired] string? ExternalReferenceType,
    [property: JsonRequired] string? ExternalScope,
    [property: JsonRequired] string? ResourcePath)
{
    public static TechnicalResourceDefinition? From(PutTechnicalRoleResourceRequest? value) => value is null ? null : new(
        value.Code, value.ResourceType, value.ExternalReference, value.ExternalReferenceType, value.ExternalScope, value.ResourcePath);
    public PutTechnicalRoleResourceRequest ToRoleRequest() => new()
    { Code = Code, ResourceType = ResourceType, ExternalReference = ExternalReference, ExternalReferenceType = ExternalReferenceType, ExternalScope = ExternalScope, ResourcePath = ResourcePath };
    public static TechnicalResourceDefinition? From(PutTechnicalPermissionResourceRequest? value) => value is null ? null : new(
        value.Code, value.ResourceType, value.ExternalReference, value.ExternalReferenceType, value.ExternalScope, value.ResourcePath);
    public PutTechnicalPermissionResourceRequest ToPermissionRequest() => new()
    { Code = Code, ResourceType = ResourceType, ExternalReference = ExternalReference, ExternalReferenceType = ExternalReferenceType, ExternalScope = ExternalScope, ResourcePath = ResourcePath };
}
