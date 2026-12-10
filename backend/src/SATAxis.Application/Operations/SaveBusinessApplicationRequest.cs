using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveBusinessApplicationRequest(
    string Code,
    string Name,
    string? Description,
    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] string? Criticality,
    Guid? FunctionalOwnerPersonId,
    Guid? TechnicalOwnerPersonId,
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] [param: RegularExpression(BusinessApplicationConfiguredStatuses.ValidationPattern)] string? Status,
    string? CertificationFrequency,
    IReadOnlyList<Guid>? BusinessProcessIds = null,
    IReadOnlyList<Guid>? ConnectorIds = null
)
{
    [MaxLength(4000)] public string? OperationReason { get; init; }
}
