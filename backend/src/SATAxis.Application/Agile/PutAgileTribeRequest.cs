using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Agile;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutAgileTribeRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required, MaxLength(64)] public string Code { get; init; } = string.Empty;
    [JsonRequired, Required, MaxLength(160)] public string Name { get; init; } = string.Empty;
    [JsonRequired, Required, RegularExpression(AgileModelStatuses.ValidationPattern)]
    public string Status { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true), MaxLength(1000)] public string Description { get; init; } = string.Empty;
    [JsonRequired] public Guid OwnerPersonId { get; init; }
    [JsonRequired] public Guid? SponsorOrganizationUnitId { get; init; }
    [JsonRequired] [JsonConverter(typeof(ExactInstantJsonConverter))] public DateTimeOffset? ValidFrom { get; init; }
    [JsonRequired] [JsonConverter(typeof(ExactInstantJsonConverter))] public DateTimeOffset? ValidTo { get; init; }
    [JsonRequired, Required, MaxLength(500)] public IReadOnlyList<Guid> BusinessProcessIds { get; init; } = [];
    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (OwnerPersonId == Guid.Empty || SponsorOrganizationUnitId == Guid.Empty)
            yield return new ValidationResult("Las referencias de Tribe deben usar identificadores públicos válidos.");
        if (ValidFrom >= ValidTo) yield return new ValidationResult("La fecha y hora hasta deben ser posteriores a la fecha y hora desde.", [nameof(ValidTo)]);
        if (BusinessProcessIds is not null && (BusinessProcessIds.Contains(Guid.Empty) || BusinessProcessIds.Distinct().Count() != BusinessProcessIds.Count))
            yield return new ValidationResult("Los Procesos de Negocio deben ser válidos y no repetidos.", [nameof(BusinessProcessIds)]);
    }
    public SaveAgileStructureRequest ToSaveRequest() =>
        new(Code, Name, Description, null, Status, ValidFrom, ValidTo, null, OwnerPersonId, null, null, null, SponsorOrganizationUnitId, Convert.ToBase64String(RowVersion), OperationReason)
        { RequestedProperties = RequestedProperties, BusinessProcessIds = BusinessProcessIds };

    public static PutAgileTribeRequest From(AgileStructureModel model) => From(AgileStructureUpdateContract.FromModel(model));
    public static PutAgileTribeRequest From(SaveAgileStructureRequest r) => new()
    {
        Code = r.Code.Trim(), Name = r.Name.Trim(), Status = r.Status?.Trim() ?? "Activo",
        RowVersion = Convert.FromBase64String(r.RowVersion ?? string.Empty), OperationReason = r.Reason,
        Description = r.Description?.Trim() ?? string.Empty,
        OwnerPersonId = r.OwnerPersonId ?? Guid.Empty,
        SponsorOrganizationUnitId = r.SponsorOrganizationUnitId,
        ValidFrom = AgileStructureUpdateContract.Date(r.ValidFrom),
        ValidTo = AgileStructureUpdateContract.Date(r.ValidTo),
        BusinessProcessIds = r.BusinessProcessIds.Distinct().Order().ToArray()
    };
}
