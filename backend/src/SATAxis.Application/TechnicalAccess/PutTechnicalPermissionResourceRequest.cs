using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.TechnicalAccess;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutTechnicalPermissionResourceRequest
{
    [JsonRequired, MaxLength(64)] public string Code { get; init; } = string.Empty;
    [JsonRequired, Required, MaxLength(64)] public string ResourceType { get; init; } = string.Empty;
    [JsonRequired, MaxLength(512)] public string? ExternalReference { get; init; }
    [JsonRequired, MaxLength(64)] public string? ExternalReferenceType { get; init; }
    [JsonRequired, MaxLength(256)] public string? ExternalScope { get; init; }
    [JsonRequired, MaxLength(2048)] public string? ResourcePath { get; init; }
    public TechnicalAccessResourceDefinitionModel ToModel(Guid? technicalAccessResourceId) => new(technicalAccessResourceId, Code.Trim(), ResourceType.Trim(),
        ExternalReference?.Trim(), ExternalReferenceType?.Trim(), ExternalScope?.Trim(), ResourcePath?.Trim());

    public static PutTechnicalPermissionResourceRequest? From(TechnicalAccessResourceDefinitionModel? value) => value is null ? null : new()
    {
        Code = value.Code.Trim(), ResourceType = value.ResourceType.Trim(),
        ExternalReference = TechnicalModelUpdateContract.Optional(value.ExternalReference),
        ExternalReferenceType = TechnicalModelUpdateContract.Optional(value.ExternalReferenceType),
        ExternalScope = TechnicalModelUpdateContract.Optional(value.ExternalScope), ResourcePath = TechnicalModelUpdateContract.Optional(value.ResourcePath),
    };
}
