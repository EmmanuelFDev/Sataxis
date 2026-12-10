using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Matrices;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutSecurityMatrixRequest : PutRequest, IValidatableObject
{
    [JsonRequired, Required(ErrorMessage = "El campo Code no puede estar ausente ni vacío.")]
    [MaxLength(450, ErrorMessage = "El código admite hasta 450 caracteres.")]
    public string Code { get; init; } = string.Empty;
    [JsonRequired, Required(ErrorMessage = "El campo Name no puede estar ausente ni vacío.")]
    [MaxLength(200, ErrorMessage = "El nombre admite hasta 200 caracteres.")]
    public string Name { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true, ErrorMessage = "El campo Description no puede estar ausente ni ser nulo.")]
    public string Description { get; init; } = string.Empty;
    [MaxLength(80, ErrorMessage = "El campo admite hasta 80 caracteres.")] [JsonRequired, Required(ErrorMessage = "El campo MatrixType no puede estar ausente ni vacío.")]
    public string MatrixType { get; init; } = string.Empty;
    [JsonRequired]
    public Guid? TechnicalPlatformId { get; init; }
    [JsonRequired]
    public Guid? BusinessApplicationId { get; init; }
    [JsonRequired]
    public Guid? OrganizationUnitId { get; init; }
    [JsonRequired]
    public Guid? OwnerPersonId { get; init; }
    [JsonRequired]
    public DateTimeOffset? EffectiveFrom { get; init; }
    [JsonRequired]
    public DateTimeOffset? EffectiveTo { get; init; }
    [JsonRequired, Required(AllowEmptyStrings = true, ErrorMessage = "El campo Notes no puede estar ausente ni ser nulo.")]
    public string Notes { get; init; } = string.Empty;
    public SaveSecurityMatrixRequest ToSaveRequest(Guid matrixGroupId) => new(matrixGroupId, Code.Trim(), Name.Trim(), Description.Trim(), MatrixType.Trim(), TechnicalPlatformId, BusinessApplicationId, OrganizationUnitId, OwnerPersonId, EffectiveFrom, EffectiveTo, Notes.Trim());
    public static PutSecurityMatrixRequest From(SecurityMatrixResponse value) => new()
    {
        Code = value.Code,
        Name = value.Name,
        Description = value.Description,
        MatrixType = value.MatrixType,
        TechnicalPlatformId = value.TechnicalPlatformId,
        BusinessApplicationId = value.BusinessApplicationId,
        OrganizationUnitId = value.OrganizationUnitId,
        OwnerPersonId = value.OwnerPersonId,
        EffectiveFrom = value.EffectiveFrom,
        EffectiveTo = value.EffectiveTo,
        Notes = value.Notes,
        RowVersion = value.RowVersion.ToArray()
    };
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (new[] { TechnicalPlatformId, BusinessApplicationId, OrganizationUnitId, OwnerPersonId }.Any(id => id == Guid.Empty))
            yield return new ValidationResult("Los identificadores de referencia no pueden estar vacíos.");
        if (EffectiveFrom.HasValue && EffectiveTo.HasValue && EffectiveTo < EffectiveFrom)
            yield return new ValidationResult("El fin de vigencia no puede ser anterior al inicio.");
    }
}
