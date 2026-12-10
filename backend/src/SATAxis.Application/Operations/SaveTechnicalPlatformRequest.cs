using System.ComponentModel.DataAnnotations;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveTechnicalPlatformRequest(
    string Code,
    [MaxLength(180, ErrorMessage = "El nombre admite hasta 180 caracteres.")] string Name,
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] string Type,
    string Description,
    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] string Criticality,
    Guid? TechnicalOwnerPersonId,
    Guid? FunctionalOwnerPersonId,
    Guid? SecurityOwnerPersonId,
    string Environment,
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] string Status,
    string? OperationReason = null
);
