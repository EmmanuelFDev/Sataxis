using SATAxis.Application.Common;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Agile;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveAgileStructureRoleConfigurationRequest(
    string StructureType,
    Guid StructureId,
    Guid AgileRoleId,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? ValidFrom,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? ValidTo,
    IReadOnlyList<Guid>? TechnicalRoleIds,
    IReadOnlyList<Guid>? TechnicalPermissionIds,
    string? Reason
)
{
    [RegularExpression(AgileStructureRoleConfigurationStatuses.ValidationPattern,
        ErrorMessage = "El estado debe ser Activo o Inactivo.")]
    public string Status { get; init; } = "Activo";
    public string? RowVersion { get; init; }
    [JsonIgnore] public long InternalStructureId { get; init; }
    [JsonIgnore] public long InternalAgileRoleId { get; init; }
    [JsonIgnore] public IReadOnlyList<long>? InternalTechnicalRoleIds { get; init; }
    [JsonIgnore] public IReadOnlyList<long>? InternalTechnicalPermissionIds { get; init; }
}
