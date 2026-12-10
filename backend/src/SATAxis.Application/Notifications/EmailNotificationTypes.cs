namespace SATAxis.Application.Notifications;

/// <summary>Finalidades del primer canal de correo; independientes de su futura agrupación configurable.</summary>
public static class EmailNotificationTypes
{
    public const string ApprovalRequested = nameof(ApprovalRequested);
    public const string ApprovalLevelCompleted = nameof(ApprovalLevelCompleted);
    public const string RequestApproved = nameof(RequestApproved);
    public const string RequestRejected = nameof(RequestRejected);
    public const string RequestCancelled = nameof(RequestCancelled);
    public const string OperationReasonRequested = nameof(OperationReasonRequested);
    public const string LogicalAccountResolutionRequested = nameof(LogicalAccountResolutionRequested);
    public const string CertificationEvaluationFinished = nameof(CertificationEvaluationFinished);
    public const string ReportExportFinished = nameof(ReportExportFinished);
    public const string CertificationPdfExportFinished = nameof(CertificationPdfExportFinished);

    public static readonly IReadOnlyList<string> All = [ApprovalRequested, ApprovalLevelCompleted, RequestApproved,
        RequestRejected, RequestCancelled, OperationReasonRequested, LogicalAccountResolutionRequested,
        CertificationEvaluationFinished, ReportExportFinished, CertificationPdfExportFinished];

    public static bool IsActionable(string type)
        => type is ApprovalRequested or OperationReasonRequested or LogicalAccountResolutionRequested;

    public static string TemplateKey(string type) => type switch
    {
        CertificationEvaluationFinished => "Campaign",
        ReportExportFinished or CertificationPdfExportFinished => "Report",
        _ => type
    };
}
