using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutSoDRuleRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required(ErrorMessage = "El campo Code es obligatorio.")]
    [MaxLength(450, ErrorMessage = "El código admite hasta 450 caracteres.")]
    public string Code { get; init; } = string.Empty;

    [JsonRequired, Required(ErrorMessage = "El campo Name es obligatorio.")]
    [MaxLength(200, ErrorMessage = "El nombre admite hasta 200 caracteres.")]
    public string Name { get; init; } = string.Empty;

    [JsonRequired, Required(AllowEmptyStrings = true, ErrorMessage = "El campo Description no puede ser nulo.")]
    public string Description { get; init; } = string.Empty;

    [JsonRequired]
    public Guid? TechnicalPlatformId { get; init; }

    [JsonRequired]
    public Guid? BusinessApplicationId { get; init; }

    [JsonRequired]
    public Guid? FirstTechnicalRoleId { get; init; }

    [JsonRequired]
    public Guid? SecondTechnicalRoleId { get; init; }

    [JsonRequired]
    public Guid? FirstTechnicalPermissionId { get; init; }

    [JsonRequired]
    public Guid? SecondTechnicalPermissionId { get; init; }

    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required(ErrorMessage = "El campo IncompatibilityType es obligatorio.")]
    public string IncompatibilityType { get; init; } = string.Empty;

    [JsonRequired, Required(ErrorMessage = "El campo DefinitionSource es obligatorio.")]
    public string DefinitionSource { get; init; } = string.Empty;

    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] [JsonRequired, Required(ErrorMessage = "El campo Severity es obligatorio.")]
    [RegularExpression("Low|Medium|High|Critical", ErrorMessage = "La severidad debe ser Low, Medium, High o Critical.")]
    public string Severity { get; init; } = string.Empty;

    [JsonRequired]
    public bool RequiresAccessException { get; init; }

    [JsonRequired]
    public DateTimeOffset? ValidFrom { get; init; }

    [JsonRequired]
    public DateTimeOffset? ValidTo { get; init; }

    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [JsonRequired, Required(ErrorMessage = "El campo Status es obligatorio.")]
    [RegularExpression("Active|Inactive", ErrorMessage = "El estado debe ser Active o Inactive.")]
    public string Status { get; init; } = string.Empty;

    public SaveSoDRuleRequest ToSaveRequest() => new(Code.Trim(), Name.Trim(), Description.Trim(), TechnicalPlatformId, BusinessApplicationId, FirstTechnicalRoleId, SecondTechnicalRoleId, FirstTechnicalPermissionId, SecondTechnicalPermissionId, IncompatibilityType.Trim(), DefinitionSource.Trim(), null, Severity.Trim(), RequiresAccessException, ValidFrom, ValidTo, Status.Trim()) { OperationReason = OperationReason };

    public static PutSoDRuleRequest From(SoDRuleResponse value) => new()
    {
        Code = value.Code,
        Name = value.Name,
        Description = value.Description,
        TechnicalPlatformId = value.TechnicalPlatformId,
        BusinessApplicationId = value.BusinessApplicationId,
        FirstTechnicalRoleId = value.FirstTechnicalRoleId,
        SecondTechnicalRoleId = value.SecondTechnicalRoleId,
        FirstTechnicalPermissionId = value.FirstTechnicalPermissionId,
        SecondTechnicalPermissionId = value.SecondTechnicalPermissionId,
        IncompatibilityType = value.IncompatibilityType,
        DefinitionSource = value.DefinitionSource,
        Severity = value.Severity,
        RequiresAccessException = value.RequiresAccessException,
        ValidFrom = value.ValidFrom,
        ValidTo = value.ValidTo,
        Status = value.Status,
        RowVersion = value.RowVersion.ToArray()
    };

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (FirstTechnicalRoleId.HasValue == FirstTechnicalPermissionId.HasValue
            || SecondTechnicalRoleId.HasValue == SecondTechnicalPermissionId.HasValue)
            yield return new ValidationResult("Debe indicar exactamente un Rol o un Permiso Técnico en cada lado de la regla.");
        if ((FirstTechnicalRoleId.HasValue && FirstTechnicalRoleId == SecondTechnicalRoleId)
            || (FirstTechnicalPermissionId.HasValue && FirstTechnicalPermissionId == SecondTechnicalPermissionId))
            yield return new ValidationResult("Los dos lados de la incompatibilidad deben ser distintos.");
        if (new[] { TechnicalPlatformId, BusinessApplicationId, FirstTechnicalRoleId, SecondTechnicalRoleId,
            FirstTechnicalPermissionId, SecondTechnicalPermissionId }.Any(id => id == Guid.Empty))
            yield return new ValidationResult("Los identificadores de referencia no pueden estar vacíos.");
        if (ValidFrom.HasValue && ValidTo.HasValue && ValidTo < ValidFrom)
            yield return new ValidationResult("La fecha de fin de vigencia no puede ser anterior a la fecha de inicio.");
    }
}
