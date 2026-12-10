using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.TechnicalAccess;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutTechnicalRoleRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required(AllowEmptyStrings = true), MaxLength(64)] public string Action { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true), MaxLength(32)] public string AccessRight { get; init; } = string.Empty;
    [JsonRequired] public Guid? AccessMechanismId { get; init; }
    [JsonRequired, Required, MaxLength(64)] public string Code { get; init; } = string.Empty;
    [JsonRequired, Required, MaxLength(180)] public string Name { get; init; } = string.Empty;
    [JsonRequired] public Guid? BusinessApplicationId { get; init; }
    [JsonRequired] public Guid? ConnectorId { get; init; }
    [JsonRequired, Required(AllowEmptyStrings = true), MaxLength(2000)] public string Description { get; init; } = string.Empty;
    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] [JsonRequired, Required, RegularExpression("^(Low|Medium|High|Critical)$")] public string Criticality { get; init; } = string.Empty;
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required, RegularExpression(TechnicalAccessConfiguredStatuses.ValidationPattern)] public string Status { get; init; } = string.Empty;
    [JsonRequired, Required, RegularExpression("^(LogicalContainer|PlatformEntitlement)$")] public string MaterializationMode { get; init; } = string.Empty;
    [JsonRequired, Required, RegularExpression("^(ContentsOnly|RoleOnly|RoleAndContents)$")] public string DefaultTargetScope { get; init; } = string.Empty;
    [JsonRequired] public Guid? TechnicalAccessResourceId { get; init; }
    [JsonRequired] public PutTechnicalRoleResourceRequest? Resource { get; init; }
    [JsonRequired, Required, MaxLength(1000)] public Guid[] TechnicalPermissionIds { get; init; } = [];
    [JsonRequired, Required, MaxLength(1000)] public PutTechnicalRoleRelationRequest[] RoleRelations { get; init; } = [];
    [JsonRequired, Required, MaxLength(20)] public PutTechnicalRoleOperationRequest[] Operations { get; init; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext context)
    {
        if (MaterializationMode == "LogicalContainer" && (BusinessApplicationId.HasValue || ConnectorId.HasValue))
            yield return new ValidationResult("Un contenedor lógico no define una Aplicación ni un Conector propios.");
        if (MaterializationMode == "PlatformEntitlement" && (!BusinessApplicationId.HasValue || !ConnectorId.HasValue))
            yield return new ValidationResult("Un Rol Técnico físico requiere Aplicación y Conector.");
        if (BusinessApplicationId == Guid.Empty || ConnectorId == Guid.Empty || TechnicalAccessResourceId == Guid.Empty
            || TechnicalPermissionIds.Contains(Guid.Empty) || TechnicalPermissionIds.Distinct().Count() != TechnicalPermissionIds.Length
            || RoleRelations.Any(x => x is null || x.ContributingTechnicalRoleId == Guid.Empty)
            || RoleRelations.Select(x => x?.ContributingTechnicalRoleId).Distinct().Count() != RoleRelations.Length
            || Operations.Any(x => x is null)
            || Operations.Select(x => x?.OperationType?.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Operations.Length)
            yield return new ValidationResult("Las referencias deben ser públicas, válidas y no repetidas.");
        foreach (var error in TechnicalModelUpdateContract.ValidateMembers(RoleRelations.Cast<object?>().Concat(Operations).Append(Resource))) yield return error;
    }

    public SaveTechnicalRoleModelRequest ToSaveRequest() => new(Code, Name, BusinessApplicationId, ConnectorId, Description,
        Criticality, Status, TechnicalPermissionIds, Convert.ToBase64String(RowVersion), OperationReason, MaterializationMode,
        DefaultTargetScope, TechnicalAccessResourceId, Resource, RoleRelations.Select(x => x.ToModel()).ToArray(),
        Operations.Select(x => x.ToModel()).ToArray())
        { RequestedProperties = RequestedProperties, Action = Action, AccessRight = AccessRight, AccessMechanismId = AccessMechanismId };

    public static PutTechnicalRoleRequest From(TechnicalRoleModelReadModel value) => From(value, forComparison: false);
    internal static PutTechnicalRoleRequest From(TechnicalRoleModelReadModel value, bool forComparison) => new()
    {
        RowVersion = Convert.FromBase64String(value.RowVersion), Code = value.Code.Trim(), Name = value.Name.Trim(),
        BusinessApplicationId = value.BusinessApplicationId, ConnectorId = value.ConnectorId,
        AccessMechanismId = value.AccessMechanismId, Action = value.Action, AccessRight = value.AccessRight,
        Description = value.Description.Trim(), Criticality = value.Criticality.Trim(), Status = value.Status.Trim(),
        MaterializationMode = value.MaterializationMode, DefaultTargetScope = value.DefaultTargetScope,
        TechnicalAccessResourceId = value.TechnicalAccessResourceId,
        Resource = forComparison && value.Resource?.Id is Guid resourceId && resourceId != Guid.Empty && resourceId == value.TechnicalAccessResourceId
            ? null : PutTechnicalRoleResourceRequest.From(value.Resource),
        TechnicalPermissionIds = value.TechnicalPermissions.Select(x => x.Id).Order().ToArray(),
        RoleRelations = (value.RoleRelations ?? []).OrderBy(x => x.ContributingTechnicalRoleId).Select(PutTechnicalRoleRelationRequest.From).ToArray(),
        Operations = value.MaterializationMode == "LogicalContainer" ? [] : new[] { "Query", "Grant", "Revoke", "Verify", "Rollback" }
            .Select(type => value.Operations?.FirstOrDefault(operation => operation.OperationType == type)
                ?? new TechnicalRoleOperationModel(null, type, "Inherited", null, null, null, null, null, null, "Active"))
            .OrderBy(x => x.OperationType).Select(PutTechnicalRoleOperationRequest.From)
            .Where(operation => !forComparison || !PutTechnicalRoleOperationRequest.IsInheritedDefault(operation)).ToArray()
    };
}
