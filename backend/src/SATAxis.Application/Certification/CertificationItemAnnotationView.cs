namespace SATAxis.Application.Certification;

public sealed record CertificationItemAnnotationView(
    int AnnotationNumber,
    string Comment,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    bool HasAttachment,
    string FileName,
    string ContentType,
    long FileSize,
    string ContentHash
);
