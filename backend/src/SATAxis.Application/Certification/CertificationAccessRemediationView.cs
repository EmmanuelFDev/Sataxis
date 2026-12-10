using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationAccessRemediationView(
    Guid Id,
    Guid ItemId,
    Guid CertificationCampaignRunId,
    Guid CampaignId,
    string CampaignName,
    string TaskNumber,
    string Type,
    string Status,
    string RecommendedAction,
    bool Automatic,
    bool IsDryRunOnly,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExecutedAt,
    DateTimeOffset? VerifiedAt,
    string Result,
    string EvidenceReference,
    string Comment,
    string Error,
    string PersonDisplayName,
    string EmployeeNumber,
    string FunctionalPositionName,
    string TribeName,
    string SquadName,
    string AccountName,
    string ApplicationName,
    string RoleName,
    string PermissionName,
    string FindingType,
    string Severity
);
