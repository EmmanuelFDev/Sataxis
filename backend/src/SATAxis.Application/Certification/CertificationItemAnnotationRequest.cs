namespace SATAxis.Application.Certification;

public sealed record CertificationItemAnnotationRequest(
    string Comment = "",
    string? FileName = null,
    string? ContentType = null,
    byte[]? FileContent = null
);
