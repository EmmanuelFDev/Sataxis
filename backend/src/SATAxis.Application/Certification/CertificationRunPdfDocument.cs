namespace SATAxis.Application.Certification;

public sealed record CertificationRunPdfDocument(
    string TemplateVersion,
    DateTimeOffset PreparedAt,
    string TimeZoneId,
    string IanaTimeZone,
    string RequestedBy,
    CertificationRunPdfData Data)
{
    public CertificationPdfSections Sections { get; init; } = new();

    public const string CurrentTemplateVersion = "certification-run-pdf-v1";
    public const string ReportCode = "CERT_RUN_DETAIL";
}
