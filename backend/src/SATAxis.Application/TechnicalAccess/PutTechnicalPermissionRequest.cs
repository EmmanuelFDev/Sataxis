using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.TechnicalAccess;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutTechnicalPermissionRequest : PutRequest, IValidatableObject
{
    [JsonRequired] public Guid? AccessMechanismId { get; init; }
    [JsonRequired, Required, MaxLength(64)] public string Code { get; init; } = string.Empty;
    [JsonRequired, Required, MaxLength(180)] public string Name { get; init; } = string.Empty;
    [JsonRequired] public Guid BusinessApplicationId { get; init; }
    [JsonRequired] public Guid ConnectorId { get; init; }
    [JsonRequired] public Guid? TechnicalAccessResourceId { get; init; }
    [JsonRequired] public PutTechnicalPermissionResourceRequest? Resource { get; init; }
    [JsonRequired, Required] public string Action { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true), MaxLength(32)] public string AccessRight { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true), MaxLength(2000)] public string Description { get; init; } = string.Empty;
    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] [JsonRequired, Required, RegularExpression("^(Low|Medium|High|Critical)$")] public string Criticality { get; init; } = string.Empty;
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required, RegularExpression(TechnicalAccessConfiguredStatuses.ValidationPattern)] public string Status { get; init; } = string.Empty;
    [JsonRequired, Required, MaxLength(20)] public PutTechnicalPermissionOperationRequest[] Operations { get; init; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (BusinessApplicationId == Guid.Empty || ConnectorId == Guid.Empty || TechnicalAccessResourceId == Guid.Empty
            || Operations.Any(x => x is null)
            || Operations.Select(x => x?.OperationType?.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Operations.Length)
            yield return new ValidationResult("Las referencias deben ser públicas, válidas y no repetidas.");
        foreach (var error in TechnicalModelUpdateContract.ValidateMembers(Operations.Cast<object?>().Append(Resource))) yield return error;
    }

    public SaveTechnicalPermissionModelRequest ToSaveRequest() => new(Code, Name, BusinessApplicationId, ConnectorId,
        TechnicalAccessResourceId, Resource, Action, Description, Criticality, Status, Convert.ToBase64String(RowVersion),
        OperationReason, Operations.Select(x => x.ToModel()).ToArray()) { RequestedProperties = RequestedProperties, AccessRight = AccessRight, AccessMechanismId = AccessMechanismId };

    public static PutTechnicalPermissionRequest From(TechnicalPermissionModelReadModel value) => From(value, forComparison: false);
    internal static PutTechnicalPermissionRequest From(TechnicalPermissionModelReadModel value, bool forComparison) => new()
    {
        RowVersion = Convert.FromBase64String(value.RowVersion), Code = value.Code.Trim(), Name = value.Name.Trim(),
        BusinessApplicationId = value.BusinessApplicationId, ConnectorId = value.ConnectorId,
        AccessMechanismId = value.AccessMechanismId,
        TechnicalAccessResourceId = value.TechnicalAccessResourceId,
        Resource = forComparison && value.Resource.Id is Guid resourceId && resourceId != Guid.Empty && resourceId == value.TechnicalAccessResourceId
            ? null : PutTechnicalPermissionResourceRequest.From(value.Resource),
        Action = value.Action, AccessRight = value.AccessRight, Description = value.Description.Trim(), Criticality = value.Criticality.Trim(), Status = value.Status.Trim(),
        Operations = value.Operations.OrderBy(x => x.OperationType).Select(PutTechnicalPermissionOperationRequest.From).ToArray()
    };
}
