using System.ComponentModel.DataAnnotations;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SaveSoDViolationRequest(
    Guid SoDRuleId,
    Guid? PersonId,
    Guid? AccountId,
    Guid? TechnicalPlatformId,
    Guid? BusinessApplicationId,
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] string Status,
    [MaxLength(32, ErrorMessage = "El campo admite hasta 32 caracteres.")] string Severity,
    string Details,
    Guid? AccessDeviationId,
    DateTimeOffset DetectedAt
);
