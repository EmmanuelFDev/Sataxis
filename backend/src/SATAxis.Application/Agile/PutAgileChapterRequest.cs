using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Agile;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutAgileChapterRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required, MaxLength(64)] public string Code { get; init; } = string.Empty;
    [JsonRequired, Required, MaxLength(180)] public string Name { get; init; } = string.Empty;
    [JsonRequired, Required, RegularExpression(AgileModelStatuses.ValidationPattern)]
    public string Status { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true), MaxLength(1000)] public string Description { get; init; } = string.Empty;
    [JsonRequired] public Guid OwnerPersonId { get; init; }
    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (OwnerPersonId == Guid.Empty)
            yield return new ValidationResult("Las referencias de Chapter deben usar identificadores públicos válidos.");

    }
    public SaveAgileStructureRequest ToSaveRequest() =>
        new(Code, Name, Description, null, Status, null, null, null, OwnerPersonId, null, null, null, null, Convert.ToBase64String(RowVersion), OperationReason)
        { RequestedProperties = RequestedProperties };

    public static PutAgileChapterRequest From(AgileStructureModel model) => From(AgileStructureUpdateContract.FromModel(model));
    public static PutAgileChapterRequest From(SaveAgileStructureRequest r) => new()
    {
        Code = r.Code.Trim(), Name = r.Name.Trim(), Status = r.Status?.Trim() ?? "Activo",
        RowVersion = Convert.FromBase64String(r.RowVersion ?? string.Empty), OperationReason = r.Reason,
        Description = r.Description?.Trim() ?? string.Empty,
        OwnerPersonId = r.OwnerPersonId ?? Guid.Empty
    };
}
