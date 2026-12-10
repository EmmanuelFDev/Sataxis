using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutOrganizationUnitTypeRequest : PutRequest
{
    [JsonRequired, Required(ErrorMessage = "El código es obligatorio.")]
    [MaxLength(64, ErrorMessage = "El código admite hasta 64 caracteres.")]
    public string Code { get; init; } = string.Empty;

    [JsonRequired, Required(ErrorMessage = "El nombre es obligatorio.")]
    [MaxLength(120, ErrorMessage = "El nombre admite hasta 120 caracteres.")]
    public string Name { get; init; } = string.Empty;

    [JsonRequired]
    public Guid? CompanyId { get; init; }

    [JsonRequired, Required(AllowEmptyStrings = true, ErrorMessage = "La descripción no puede ser nula.")]
    [MaxLength(1000, ErrorMessage = "La descripción admite hasta 1000 caracteres.")]
    public string Description { get; init; } = string.Empty;

    [JsonRequired, Required(ErrorMessage = "El estado es obligatorio.")]
    [RegularExpression("(?i:Active|Inactive)", ErrorMessage = "El estado debe ser Active o Inactive.")]
    public string Status { get; init; } = string.Empty;

    public SaveOrganizationUnitTypeRequest ToSaveRequest() => new(CompanyId, Code.Trim(), Name.Trim(), Description.Trim(), Status.Equals("Active", StringComparison.OrdinalIgnoreCase) ? "Active" : "Inactive", OperationReason);

    public static PutOrganizationUnitTypeRequest From(OrganizationUnitTypeResponse value) => new()
    {
        Code = value.Code, Name = value.Name, CompanyId = value.CompanyId,
        Description = value.Description, Status = value.Status, RowVersion = value.RowVersion.ToArray()
    };
}
