using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationItemAttachmentContent(
    int AnnotationNumber,
    string FileName,
    string ContentType,
    long FileSize,
    string ContentHash,
    byte[] Content
);
