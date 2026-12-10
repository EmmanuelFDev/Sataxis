using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record AccessReconciliationResultPublicResponse(
    Guid AccessReconciliationRunId,
    string DetectedTechnicalAccessExternalId,
    Guid? PersonId,
    Guid? AccountId,
    Guid? TechnicalPlatformId,
    Guid? BusinessApplicationId,
    Guid? TechnicalRoleId,
    Guid? TechnicalPermissionId,
    string ResultType,
    string Severity,
    string Details,
    DateTimeOffset CreatedAt
);
