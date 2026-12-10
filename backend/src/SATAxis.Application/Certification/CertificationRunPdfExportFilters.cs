namespace SATAxis.Application.Certification;

public sealed record CertificationRunPdfExportFilters(
    Guid RunId,
    string Campaign,
    string ReportTimeZone,
    string TemplateVersion,
    DateTimeOffset PreparedAt,
    CertificationPdfSections? Sections = null);
