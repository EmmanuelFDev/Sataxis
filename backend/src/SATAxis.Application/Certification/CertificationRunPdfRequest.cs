namespace SATAxis.Application.Certification;

public sealed record CertificationRunPdfRequest(Guid RequestId, CertificationPdfSections? Sections = null);
