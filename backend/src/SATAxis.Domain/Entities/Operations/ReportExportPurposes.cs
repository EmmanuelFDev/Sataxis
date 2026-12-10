namespace SATAxis.Domain.Entities;

public static class ReportExportPurposes
{
    public const string Unspecified = "Unspecified";
    public const string Report = "ReportExport";
    public const string ScheduledReport = "ScheduledReport";
    public const string CertificationPdf = "CertificationPdf";
    public const string List = "ListExport";

    public static bool SendsCompletionEmail(string purpose)
        => purpose is Report or ScheduledReport or CertificationPdf;
}
