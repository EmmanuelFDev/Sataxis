using System.ComponentModel.DataAnnotations;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SaveTechnicalRoleRequest(
    string Code,
    string Name,
    string MaterializationMode,
    string DefaultTargetScope,
    Guid? BusinessApplicationId,
    Guid? ConnectorId,
    Guid? TechnicalAccessResourceId,
    string Description,
    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] string Criticality,
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [param: RegularExpression(SATAxis.Application.TechnicalAccess.TechnicalAccessConfiguredStatuses.ValidationPattern)] string Status
)
{
    public string Action { get; init; } = string.Empty;
    public string AccessRight { get; init; } = string.Empty;
    public Guid? AccessMechanismId { get; init; }
    [MaxLength(4000)] public string? Reason { get; init; }
}
