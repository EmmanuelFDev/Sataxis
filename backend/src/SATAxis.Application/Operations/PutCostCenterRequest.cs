using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutCostCenterRequest : PutRequest
{
    [JsonRequired, Required(ErrorMessage = "El código es obligatorio.")]
    [MaxLength(64, ErrorMessage = "El código admite hasta 64 caracteres.")]
    public string Code { get; init; } = string.Empty;

    [JsonRequired, Required(ErrorMessage = "El nombre es obligatorio.")]
    [MaxLength(160, ErrorMessage = "El nombre admite hasta 160 caracteres.")]
    public string Name { get; init; } = string.Empty;

    [JsonRequired]
    public Guid? CompanyId { get; init; }

    [JsonRequired, Required(ErrorMessage = "El estado es obligatorio.")]
    [RegularExpression("(?i:Active|Inactive)", ErrorMessage = "El estado debe ser Active o Inactive.")]
    public string Status { get; init; } = string.Empty;

    [JsonRequired, Required(ErrorMessage = "La selección de Identidades no puede ser nula.")]
    public IReadOnlyCollection<Guid> PersonIds { get; init; } = Array.Empty<Guid>();

    public SaveCostCenterRequest ToSaveRequest() => new(
        Code.Trim(),
        Name.Trim(),
        CompanyId,
        Status.Equals("Active", StringComparison.OrdinalIgnoreCase) ? "Active" : "Inactive",
        PersonIds.ToArray(), OperationReason);

    public static PutCostCenterRequest From(CostCenterResponse value) => new()
    {
        Code = value.Code, Name = value.Name, CompanyId = value.CompanyId,
        Status = value.Status,
        PersonIds = value.Persons?.Select(person => person.Id).Order().ToArray() ?? Array.Empty<Guid>(),
        RowVersion = value.RowVersion.ToArray()
    };
}
