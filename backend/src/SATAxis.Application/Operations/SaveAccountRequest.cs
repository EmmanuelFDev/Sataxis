using System.ComponentModel.DataAnnotations;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SaveAccountRequest(
    Guid? PersonId,
    Guid TechnicalPlatformId,
    string Username,
    string? Domain,
    [MaxLength(64, ErrorMessage = "El campo admite hasta 64 caracteres.")] string AccountType,
    string Status,
    DateTimeOffset? LastLoginAt,
    DateTimeOffset? CreatedOnPlatformAt,
    DateTimeOffset? ExpiresAt,
    bool IsPrivileged,
    bool IsTechnical,
    string Source,
    string Notes
);
