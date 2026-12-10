using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Agile;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutAgileSquadRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required, MaxLength(64)] public string Code { get; init; } = string.Empty;
    [JsonRequired, Required, MaxLength(180)] public string Name { get; init; } = string.Empty;
    [JsonRequired, Required, RegularExpression(AgileModelStatuses.ValidationPattern)]
    public string Status { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true), MaxLength(1200)] public string Objective { get; init; } = string.Empty;
    [JsonRequired] public Guid TribeId { get; init; }
    [JsonRequired] public Guid ProductOwnerPersonId { get; init; }
    [JsonRequired] public Guid TechnicalLeadPersonId { get; init; }
    [JsonRequired] public Guid? FunctionalOwnerPersonId { get; init; }
    [JsonRequired] [JsonConverter(typeof(ExactInstantJsonConverter))] public DateTimeOffset? ValidFrom { get; init; }
    [JsonRequired] [JsonConverter(typeof(ExactInstantJsonConverter))] public DateTimeOffset? ValidTo { get; init; }
    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (TribeId == Guid.Empty || ProductOwnerPersonId == Guid.Empty || TechnicalLeadPersonId == Guid.Empty || FunctionalOwnerPersonId == Guid.Empty)
            yield return new ValidationResult("Las referencias de Squad deben usar identificadores públicos válidos.");
        if (ValidFrom >= ValidTo) yield return new ValidationResult("La fecha y hora hasta deben ser posteriores a la fecha y hora desde.", [nameof(ValidTo)]);

    }
    public SaveAgileStructureRequest ToSaveRequest() =>
        new(Code, Name, null, Objective, Status, ValidFrom, ValidTo, TribeId, null, ProductOwnerPersonId, TechnicalLeadPersonId, FunctionalOwnerPersonId, null, Convert.ToBase64String(RowVersion), OperationReason)
        { RequestedProperties = RequestedProperties };

    public static PutAgileSquadRequest From(AgileStructureModel model) => From(AgileStructureUpdateContract.FromModel(model));
    public static PutAgileSquadRequest From(SaveAgileStructureRequest r) => new()
    {
        Code = r.Code.Trim(), Name = r.Name.Trim(), Status = r.Status?.Trim() ?? "Activo",
        RowVersion = Convert.FromBase64String(r.RowVersion ?? string.Empty), OperationReason = r.Reason,
        Objective = r.Objective?.Trim() ?? string.Empty,
        TribeId = r.TribeId ?? Guid.Empty,
        ProductOwnerPersonId = r.ProductOwnerPersonId ?? Guid.Empty,
        TechnicalLeadPersonId = r.TechnicalLeadPersonId ?? Guid.Empty,
        FunctionalOwnerPersonId = r.FunctionalOwnerPersonId,
        ValidFrom = AgileStructureUpdateContract.Date(r.ValidFrom),
        ValidTo = AgileStructureUpdateContract.Date(r.ValidTo)
    };
}
