using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Agile;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutAgileRoleRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required, MaxLength(180)] public string Name { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true), MaxLength(1000)] public string Description { get; init; } = string.Empty;
    [JsonRequired, Required, RegularExpression(AgileModelStatuses.ValidationPattern)]
    public string Status { get; init; } = string.Empty;
    [JsonRequired] [JsonConverter(typeof(ExactInstantJsonConverter))] public DateTimeOffset? ValidFrom { get; init; }
    [JsonRequired] [JsonConverter(typeof(ExactInstantJsonConverter))] public DateTimeOffset? ValidTo { get; init; }
    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (ValidFrom >= ValidTo)
            yield return new ValidationResult("La fecha y hora hasta deben ser posteriores a la fecha y hora desde.", [nameof(ValidTo)]);
    }
    public SaveAgileRoleModelRequest ToSaveRequest(string currentCode) =>
        new(currentCode, Name, Description, Status, ValidFrom, ValidTo, OperationReason)
        { RowVersion = Convert.ToBase64String(RowVersion), RequestedProperties = RequestedProperties };

    public static PutAgileRoleRequest From(AgileRoleModelReadModel m) => new()
    {
        Name = m.Name.Trim(), Description = m.Description.Trim(), Status = m.Status.Trim(),
        ValidFrom = AgileStructureUpdateContract.Date(m.ValidFrom), ValidTo = AgileStructureUpdateContract.Date(m.ValidTo),
        RowVersion = Convert.FromBase64String(m.RowVersion)
    };
}
