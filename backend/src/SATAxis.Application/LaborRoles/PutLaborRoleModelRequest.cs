using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.LaborRoles;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutLaborRoleModelRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required, MaxLength(450)]
    public string Code { get; init; } = string.Empty;
    [JsonRequired, Required, MaxLength(450)]
    public string Name { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true)]
    public string Description { get; init; } = string.Empty;
    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] [JsonRequired, Required, RegularExpression("Low|Medium|High|Critical", ErrorMessage = "La criticidad no es válida.")]
    public string Criticality { get; init; } = "Medium";
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required, RegularExpression("Active|Inactive", ErrorMessage = "El estado no es válido.")]
    public string Status { get; init; } = "Active";
    [JsonRequired, Required]
    public IReadOnlyList<Guid> TechnicalRoleIds { get; init; } = [];
    [JsonRequired, Required]
    public IReadOnlyList<Guid> TechnicalPermissionIds { get; init; } = [];
    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        foreach (var (name, ids) in new[] { (nameof(TechnicalRoleIds), TechnicalRoleIds), (nameof(TechnicalPermissionIds), TechnicalPermissionIds) })
            if (ids is not null && (ids.Contains(Guid.Empty) || ids.Distinct().Count() != ids.Count))
                yield return new ValidationResult("Los destinos técnicos deben tener identificadores válidos y no repetidos.", [name]);
    }

    public static PutLaborRoleModelRequest From(LaborRoleModelReadModel model) => new()
    {
        Code = model.Code, Name = model.Name, Description = model.Description,
        Criticality = model.Criticality, Status = model.Status, RowVersion = Convert.FromBase64String(model.RowVersion),
        TechnicalRoleIds = model.TechnicalRoles.Select(role => role.Id).Order().ToArray(),
        TechnicalPermissionIds = model.TechnicalPermissions.Select(permission => permission.Id).Order().ToArray()
    };

    public SaveLaborRoleModelRequest ToSaveRequest() =>
        new(Code, Name, Description, Criticality, Status, TechnicalRoleIds, TechnicalPermissionIds, Convert.ToBase64String(RowVersion), OperationReason)
        { RequestedProperties = RequestedProperties };
}
