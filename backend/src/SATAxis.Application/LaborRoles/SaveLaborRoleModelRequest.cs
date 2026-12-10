using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.LaborRoles;

public sealed record SaveLaborRoleModelRequest(
    string Code,
    string Name,
    string? Description,
    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] string? Criticality,
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] string? Status,
    IReadOnlyList<Guid>? TechnicalRoleIds,
    IReadOnlyList<Guid>? TechnicalPermissionIds,
    string? RowVersion = null,
    string? Reason = null
)
{
    [JsonIgnore]
    public IReadOnlyList<string>? RequestedProperties { get; init; }
}
