using SATAxis.Domain.Entities;

namespace SATAxis.Application.Certification;

public static class CertificationItemAnnotationProjector
{
    public static CertificationItemAnnotationView Project(
        CertificationItemAnnotation annotation,
        string createdBy
    )
    {
        return new CertificationItemAnnotationView(
            annotation.AnnotationNumber,
            annotation.Comment,
            annotation.CreatedAt,
            createdBy,
            annotation.FileSize > 0,
            annotation.FileName,
            annotation.ContentType,
            annotation.FileSize,
            annotation.ContentHash
        );
    }
}
