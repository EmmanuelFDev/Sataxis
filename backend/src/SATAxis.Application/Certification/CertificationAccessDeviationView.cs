using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationAccessDeviationView(
    Guid Id,
    Guid ItemId,
    string DeviationNumber,
    string Type,
    string Status,
    string Severity,
    string Description,
    string Recommendation,
    long? PersonId,
    long? AccountId,
    long? TechnicalPlatformId,
    long? BusinessApplicationId,
    long? TechnicalPermissionId,
    string PersonDisplayName,
    string EmployeeNumber,
    string AccountName,
    string TechnicalPlatformName,
    string ApplicationName,
    string PermissionName,
    string FindingType,
    string Justification,
    long? TechnicalRoleId = null,
    string RoleName = "",
    DateTimeOffset? CreatedAt = null,
    DateTimeOffset? UpdatedAt = null,
    DateTimeOffset? DueDate = null,
    string AccessDisplayName = "",
    string AccessCode = "",
    Guid? BusinessApplicationPublicId = null,
    Guid? PersonPublicId = null
);
