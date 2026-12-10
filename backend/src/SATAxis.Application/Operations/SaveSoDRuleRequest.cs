using System.ComponentModel.DataAnnotations;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SaveSoDRuleRequest(
    string Code,
    [MaxLength(200, ErrorMessage = "El nombre admite hasta 200 caracteres.")] string Name,
    string Description,
    Guid? TechnicalPlatformId,
    Guid? BusinessApplicationId,
    Guid? FirstTechnicalRoleId,
    Guid? SecondTechnicalRoleId,
    Guid? FirstTechnicalPermissionId,
    Guid? SecondTechnicalPermissionId,
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] string IncompatibilityType,
    string DefinitionSource,
    Guid? SuggestedBySecurityMatrixVersionId,
    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] string Severity,
    bool RequiresAccessException,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidTo,
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] string Status
)
{
    [MaxLength(4000, ErrorMessage = "El motivo no puede superar los 4000 caracteres.")]
    public string? OperationReason { get; init; }
}
