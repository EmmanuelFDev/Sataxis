namespace SATAxis.Application.Certification;

public sealed record CertificationItemAnnotationContent(
    string Comment,
    string FileName,
    string ContentType,
    byte[] FileContent
);
