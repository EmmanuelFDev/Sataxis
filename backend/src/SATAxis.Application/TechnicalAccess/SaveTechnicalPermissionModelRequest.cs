using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.LaborRoles;

namespace SATAxis.Application.TechnicalAccess;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveTechnicalPermissionModelRequest(
    string Code,
    string Name,
    Guid BusinessApplicationId,
    Guid ConnectorId,
    Guid? TechnicalAccessResourceId,
    PutTechnicalPermissionResourceRequest? Resource,
    string Action,
    string? Description,
    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] string? Criticality,
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [param: RegularExpression(TechnicalAccessConfiguredStatuses.ValidationPattern)] string? Status,
    string? RowVersion = null,
    string? Reason = null,
    IReadOnlyList<TechnicalPermissionOperationModel>? Operations = null
)
{
    public Guid? AccessMechanismId { get; init; }
    [Required(AllowEmptyStrings = true), MaxLength(32)]
    public string AccessRight { get; init; } = string.Empty;

    [JsonIgnore]
    public IReadOnlyList<string>? RequestedProperties { get; init; }

    [JsonIgnore]
    public long InternalBusinessApplicationId { get; init; }

    [JsonIgnore]
    public long InternalConnectorId { get; init; }

    [JsonIgnore]
    public long? InternalTechnicalAccessResourceId { get; init; }

    [JsonIgnore]
    public TechnicalAccessResourceDefinitionModel? ResolvedResource { get; init; }
}
