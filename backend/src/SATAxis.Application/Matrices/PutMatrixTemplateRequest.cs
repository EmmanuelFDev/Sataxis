using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Matrices;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutMatrixTemplateRequest : PutRequest
{
    [JsonRequired, Required(ErrorMessage = "El código es obligatorio.")]
    public string Code { get; init; } = string.Empty;
    [JsonRequired, Required(ErrorMessage = "El nombre es obligatorio.")]
    [MaxLength(200, ErrorMessage = "El nombre admite hasta 200 caracteres.")]
    public string Name { get; init; } = string.Empty;
    [JsonRequired, Required(AllowEmptyStrings = true)]
    public string Description { get; init; } = string.Empty;
    [MaxLength(80, ErrorMessage = "El campo admite hasta 80 caracteres.")] [JsonRequired, Required(ErrorMessage = "El tipo de matriz es obligatorio.")]
    public string MatrixType { get; init; } = string.Empty;
    [JsonRequired]
    public Guid? TechnicalPlatformId { get; init; }
    [JsonRequired]
    public Guid? BusinessApplicationId { get; init; }

    [JsonRequired, Required(ErrorMessage = "La selección completa de Campos es obligatoria.")]
    public IReadOnlyList<MatrixTemplateFieldDefinition> Fields { get; init; } = [];

    public SaveMatrixTemplateRequest ToSaveRequest() =>
        new(Code, Name, Description, MatrixType, TechnicalPlatformId, BusinessApplicationId) { Fields = Fields, OperationReason = OperationReason };

    public static PutMatrixTemplateRequest From(MatrixTemplateResponse value) => new()
    {
        RowVersion = value.RowVersion.ToArray(), Code = value.Code, Name = value.Name,
        Description = value.Description, MatrixType = value.MatrixType,
        TechnicalPlatformId = value.TechnicalPlatformId, BusinessApplicationId = value.BusinessApplicationId, Fields = value.Fields
    };
}
