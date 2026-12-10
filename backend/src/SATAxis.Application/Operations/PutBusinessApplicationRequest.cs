using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutBusinessApplicationRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required, MaxLength(64)]
    public string Code { get; init; } = "";
    [JsonRequired, Required, MaxLength(180)]
    public string Name { get; init; } = "";
    [JsonRequired, Required(AllowEmptyStrings = true)]
    public string Description { get; init; } = "";
    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] [JsonRequired, Required]
    public string Criticality { get; init; } = "";
    [JsonRequired]
    public Guid? FunctionalOwnerPersonId { get; init; }
    [JsonRequired]
    public Guid? TechnicalOwnerPersonId { get; init; }
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required, RegularExpression(BusinessApplicationConfiguredStatuses.ValidationPattern)]
    public string Status { get; init; } = "";
    [JsonRequired, Required]
    public string CertificationFrequency { get; init; } = "";
    [JsonRequired, Required]
    public Guid[] BusinessProcessIds { get; init; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (BusinessProcessIds is not null && (BusinessProcessIds.Contains(Guid.Empty)
            || BusinessProcessIds.Distinct().Count() != BusinessProcessIds.Length))
            yield return new ValidationResult("Los Procesos deben tener identificadores válidos y no repetidos.", [nameof(BusinessProcessIds)]);
    }

    public SaveBusinessApplicationRequest ToSaveRequest() => new(
        Code, Name, Description, Criticality,
        FunctionalOwnerPersonId, TechnicalOwnerPersonId, Status, CertificationFrequency, BusinessProcessIds)
        { OperationReason = OperationReason };

    public PutBusinessApplicationRequest Normalize() => new()
    {
        Code = Code.Trim(), Name = Name.Trim(), Description = Description.Trim(), Criticality = Criticality.Trim(),
        FunctionalOwnerPersonId = FunctionalOwnerPersonId, TechnicalOwnerPersonId = TechnicalOwnerPersonId,
        Status = Status.Trim(), CertificationFrequency = CertificationFrequency.Trim(),
        BusinessProcessIds = BusinessProcessIds.Order().ToArray(), RowVersion = RowVersion.ToArray(),
        RequestedProperties = RequestedProperties, OperationReason = OperationReason
    };

    public static PutBusinessApplicationRequest From(BusinessApplication entity) => new()
    {
        Code = entity.Code, Name = entity.Name, Description = entity.Description,
        Criticality = entity.Criticality, FunctionalOwnerPersonId = entity.FunctionalOwnerPersonPublicId,
        TechnicalOwnerPersonId = entity.TechnicalOwnerPersonPublicId, Status = entity.Status,
        CertificationFrequency = entity.CertificationFrequency,
        BusinessProcessIds = entity.BusinessProcessPublicIds.ToArray(), RowVersion = entity.RowVersion.ToArray()
    };
}
