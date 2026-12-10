using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Positions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutPositionLaborRoleModelRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required, MaxLength(64)]
    public string Code { get; init; } = string.Empty;
    [JsonRequired, Required, MaxLength(180)]
    public string Name { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true)]
    public string Description { get; init; } = string.Empty;
    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] [JsonRequired, Required, RegularExpression("Low|Medium|High|Critical", ErrorMessage = "La criticidad no es válida.")]
    public string Criticality { get; init; } = "Medium";
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required, RegularExpression("Active|Inactive", ErrorMessage = "El estado no es válido.")]
    public string Status { get; init; } = "Active";
    [JsonRequired]
    public Guid? ResponsiblePersonId { get; init; }
    [JsonRequired, Required, MaxLength(500)]
    public IReadOnlyList<Guid> LaborRoleIds { get; init; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (LaborRoleIds is not null && (LaborRoleIds.Contains(Guid.Empty) || LaborRoleIds.Distinct().Count() != LaborRoleIds.Count))
            yield return new ValidationResult("Los Roles Laborales deben tener identificadores válidos y no repetidos.", [nameof(LaborRoleIds)]);
    }

    public static PutPositionLaborRoleModelRequest From(PositionLaborRoleModelReadModel model) => new()
    {
        ResponsiblePersonId = model.ResponsiblePersonId,
        Code = model.Code, Name = model.Name, Description = model.Description,
        Criticality = model.Criticality, Status = model.Status, RowVersion = Convert.FromBase64String(model.RowVersion),
        LaborRoleIds = model.LaborRoles.Select(role => role.Id).Order().ToArray()
    };

    public static PutPositionLaborRoleModelRequest From(SavePositionLaborRoleModelRequest value) => new()
    {
        ResponsiblePersonId = value.ResponsiblePersonId,
        Code = value.Code, Name = value.Name, Description = value.Description ?? string.Empty,
        Criticality = value.Criticality ?? "Medium", Status = value.Status ?? "Active",
        RowVersion = string.IsNullOrEmpty(value.RowVersion) ? [] : Convert.FromBase64String(value.RowVersion),
        LaborRoleIds = value.LaborRoleIds?.Order().ToArray() ?? [], RequestedProperties = value.RequestedProperties
    };

    public SavePositionLaborRoleModelRequest ToSaveRequest() =>
        new(Code, Name, Description, Criticality, Status, LaborRoleIds, Convert.ToBase64String(RowVersion), OperationReason)
        { ResponsiblePersonId = ResponsiblePersonId, RequestedProperties = RequestedProperties };
}
