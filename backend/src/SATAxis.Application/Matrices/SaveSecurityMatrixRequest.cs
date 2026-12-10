using System.ComponentModel.DataAnnotations;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Matrices;

public sealed record SaveSecurityMatrixRequest(
    Guid MatrixGroupId,
    string Code,
    string Name,
    string Description,
    [MaxLength(80, ErrorMessage = "El campo admite hasta 80 caracteres.")] string MatrixType,
    Guid? TechnicalPlatformId,
    Guid? BusinessApplicationId,
    Guid? OrganizationUnitId,
    Guid? OwnerPersonId,
    DateTimeOffset? EffectiveFrom,
    DateTimeOffset? EffectiveTo,
    string Notes
)
{
    public string? OperationReason { get; init; }
}
