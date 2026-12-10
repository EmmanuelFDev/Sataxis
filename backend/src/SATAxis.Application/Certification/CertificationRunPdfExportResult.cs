namespace SATAxis.Application.Certification;

public sealed record CertificationRunPdfExportResult(Guid ReportId, Guid QueueItemId, string Status, string Message);
