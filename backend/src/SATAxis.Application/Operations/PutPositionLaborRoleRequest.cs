using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutPositionLaborRoleRequest : PutRequest, IValidatableObject
{
    [JsonRequired]
    public Guid PositionId { get; init; }
    [JsonRequired]
    public Guid LaborRoleId { get; init; }
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required, RegularExpression("Active|Inactive", ErrorMessage = "El estado del vínculo no es válido.")]
    public string Status { get; init; } = "Active";

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (PositionId == Guid.Empty || LaborRoleId == Guid.Empty)
            yield return new ValidationResult("Debe indicar la Posición y el Rol Laboral del vínculo.");
    }

    public static PutPositionLaborRoleRequest From(PositionLaborRoleResponse value) => new()
    { PositionId = value.PositionId, LaborRoleId = value.LaborRoleId, Status = value.Status, RowVersion = value.RowVersion };

    public SavePositionLaborRoleRequest ToSaveRequest() =>
        new(PositionId, LaborRoleId, Status) { RowVersion = RowVersion, RequestedProperties = RequestedProperties, OperationReason = OperationReason };
}
