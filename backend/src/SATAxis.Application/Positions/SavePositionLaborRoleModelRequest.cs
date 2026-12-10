using SATAxis.Application.Lookups;

using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Positions;

public sealed record SavePositionLaborRoleModelRequest(
    [MaxLength(64, ErrorMessage = "El código no puede superar los 64 caracteres.")] string Code,
    [MaxLength(180, ErrorMessage = "El nombre no puede superar los 180 caracteres.")] string Name,
    string? Description,
    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] string? Criticality,
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] string? Status,
    IReadOnlyList<Guid>? LaborRoleIds,
    string? RowVersion,
    [property: JsonPropertyName("operationReason"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason
)
{
    public Guid? ResponsiblePersonId { get; init; }

    [JsonIgnore]
    public IReadOnlyList<string>? RequestedProperties { get; init; }
}
