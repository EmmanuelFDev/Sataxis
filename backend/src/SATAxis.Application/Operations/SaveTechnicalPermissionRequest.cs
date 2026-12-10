using System.ComponentModel.DataAnnotations;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SaveTechnicalPermissionRequest(
    string Code,
    string Name,
    Guid BusinessApplicationId,
    Guid ConnectorId,
    Guid TechnicalAccessResourceId,
    string Action,
    string Description,
    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] string Criticality,
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [param: RegularExpression(SATAxis.Application.TechnicalAccess.TechnicalAccessConfiguredStatuses.ValidationPattern)] string Status,
    IReadOnlyList<SATAxis.Application.TechnicalAccess.TechnicalPermissionOperationModel>? Operations = null,
    string? RowVersion = null,
    string? Reason = null
)
{
    public Guid? AccessMechanismId { get; init; }
    [Required(AllowEmptyStrings = true), MaxLength(32)] public string AccessRight { get; init; } = "";
}
