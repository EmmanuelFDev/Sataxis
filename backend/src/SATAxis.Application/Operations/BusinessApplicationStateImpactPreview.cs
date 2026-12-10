namespace SATAxis.Application.Operations;

public sealed record BusinessApplicationStateImpactPreview(
    Guid ApplicationId,
    string ApplicationCode,
    string ApplicationName,
    string Operation,
    string ConfiguredStatus,
    string RequestedStatus,
    int PersonCount,
    int AccountCount,
    int TechnicalRoleCount,
    int TechnicalPermissionCount,
    int GrantCandidateCount,
    int RevokeCandidateCount,
    IReadOnlyList<string> Warnings
);
