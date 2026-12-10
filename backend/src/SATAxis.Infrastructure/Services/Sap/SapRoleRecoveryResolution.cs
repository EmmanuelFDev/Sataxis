using SATAxis.Sap.Contracts;

namespace SATAxis.Infrastructure.Services.Sap;

internal sealed record SapRoleRecoveryResolution(
    SapRoleRecoveryApproval Approval, DateTimeOffset ObservedAt, string TargetFingerprint,
    string AccountName, string SapClient, SapRoleAssignment[] Assignments);
