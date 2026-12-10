using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationItemAnnotationProjectorTests
{
    [Fact]
    public void ProjectPreservesStoredAnnotationMetadata()
    {
        var createdAt = new DateTimeOffset(
            2026,
            9,
            3,
            12,
            30,
            0,
            TimeSpan.Zero
        );
        var annotation = new CertificationItemAnnotation
        {
            AnnotationNumber = 7,
            Comment = "Comentario",
            CreatedAt = createdAt,
            FileName = "evidencia.pdf",
            ContentType = "application/pdf",
            FileSize = 123,
            ContentHash = "abc123"
        };

        var view = CertificationItemAnnotationProjector.Project(
            annotation,
            "Usuario de prueba"
        );

        Assert.Equal(
            annotation.AnnotationNumber,
            view.AnnotationNumber
        );
        Assert.Equal(
            annotation.Comment,
            view.Comment
        );
        Assert.Equal(
            createdAt,
            view.CreatedAt
        );
        Assert.Equal(
            "Usuario de prueba",
            view.CreatedBy
        );
        Assert.True(view.HasAttachment);
        Assert.Equal(
            annotation.ContentHash,
            view.ContentHash
        );
    }
}
