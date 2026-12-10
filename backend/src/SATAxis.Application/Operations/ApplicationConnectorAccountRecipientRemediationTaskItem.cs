namespace SATAxis.Application.Operations;

public sealed record ApplicationConnectorAccountRecipientRemediationTaskItem(
    Guid Id,
    string TaskNumber,
    string RemediationType,
    Guid? TechnicalRoleId,
    Guid? TechnicalPermissionId,
    string Status,
    int ApprovalCount,
    int RequiredApprovalCount,
    string ResultSummary,
    string ErrorMessage,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExecutedAt,
    DateTimeOffset? VerifiedAt
);
