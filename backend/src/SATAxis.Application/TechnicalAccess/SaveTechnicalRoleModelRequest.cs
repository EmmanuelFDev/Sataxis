using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.LaborRoles;

namespace SATAxis.Application.TechnicalAccess;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveTechnicalRoleModelRequest(
    string Code,
    string Name,
    Guid? BusinessApplicationId,
    Guid? ConnectorId,
    string? Description,
    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] string? Criticality,
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [param: RegularExpression(TechnicalAccessConfiguredStatuses.ValidationPattern)] string? Status,
    IReadOnlyList<Guid>? TechnicalPermissionIds,
    string? RowVersion = null,
    string? Reason = null,
    string? MaterializationMode = null,
    string? DefaultTargetScope = null,
    Guid? TechnicalAccessResourceId = null,
    PutTechnicalRoleResourceRequest? Resource = null,
    IReadOnlyList<TechnicalRoleRelationModel>? RoleRelations = null,
    IReadOnlyList<TechnicalRoleOperationModel>? Operations = null
)
{
    public string Action { get; init; } = string.Empty;
    public string AccessRight { get; init; } = string.Empty;
    public Guid? AccessMechanismId { get; init; }
    [JsonIgnore]
    public IReadOnlyList<string>? RequestedProperties { get; init; }

    [JsonIgnore]
    public long? InternalBusinessApplicationId { get; init; }

    [JsonIgnore]
    public long? InternalConnectorId { get; init; }

    [JsonIgnore]
    public IReadOnlyList<long> InternalTechnicalPermissionIds { get; init; } = Array.Empty<long>();

    [JsonIgnore]
    public long? InternalTechnicalAccessResourceId { get; init; }

    [JsonIgnore]
    public TechnicalAccessResourceDefinitionModel? ResolvedResource { get; init; }
}
