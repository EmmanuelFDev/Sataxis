using System.ComponentModel.DataAnnotations;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Matrices;

public sealed record SaveMatrixTemplateRequest(
    string Code,
    [MaxLength(200, ErrorMessage = "El nombre admite hasta 200 caracteres.")] string Name,
    string Description,
    [MaxLength(80, ErrorMessage = "El campo admite hasta 80 caracteres.")] string MatrixType,
    Guid? TechnicalPlatformId,
    Guid? BusinessApplicationId
)
{
    [MaxLength(4000, ErrorMessage = "El motivo no puede superar los 4000 caracteres.")]
    public string? OperationReason { get; init; }
    public IReadOnlyList<MatrixTemplateFieldDefinition> Fields { get; init; } = [];
}
