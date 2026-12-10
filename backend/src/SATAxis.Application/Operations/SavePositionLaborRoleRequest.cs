using SATAxis.Domain.Entities;
using System.Text.Json.Serialization;
using System.ComponentModel.DataAnnotations;

namespace SATAxis.Application.Operations;

public sealed record SavePositionLaborRoleRequest(
    Guid PositionId,
    Guid LaborRoleId,
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] string Status
)
{
    [MaxLength(4000), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OperationReason { get; init; }
    [JsonIgnore]
    public byte[]? RowVersion { get; init; }
    [JsonIgnore]
    public IReadOnlyList<string>? RequestedProperties { get; init; }
}
