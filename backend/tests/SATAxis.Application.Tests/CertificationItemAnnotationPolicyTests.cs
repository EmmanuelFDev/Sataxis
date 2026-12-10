using SATAxis.Application.Certification;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class CertificationItemAnnotationPolicyTests
{
    [Fact]
    public void CommentOnlyAnnotationIsTrimmed()
    {
        var annotation = CertificationItemAnnotationPolicy.Normalize(
            new CertificationItemAnnotationRequest(
                Comment: "  comentario válido  "
            ),
            1024
        );

        Assert.Equal(
            "comentario válido",
            annotation.Comment
        );
        Assert.Equal(
            string.Empty,
            annotation.FileName
        );
        Assert.Empty(annotation.FileContent);
    }

    [Fact]
    public void EmptyAnnotationIsRejected()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            CertificationItemAnnotationPolicy.Normalize(
                new CertificationItemAnnotationRequest(),
                1024
            ));

        Assert.Equal(
            "Ingrese un comentario o seleccione un archivo de evidencia.",
            exception.Message
        );
    }

    [Fact]
    public void EvidenceFileIsNormalizedWithoutChangingItsContent()
    {
        var fileContent = new byte[]
        {
            1,
            2,
            3
        };

        var annotation = CertificationItemAnnotationPolicy.Normalize(
            new CertificationItemAnnotationRequest(
                Comment: " evidencia ",
                FileName: "C:\\temporal\\evidencia.PDF",
                ContentType: " Application/PDF ",
                FileContent: fileContent
            ),
            1024
        );

        Assert.Equal(
            "evidencia",
            annotation.Comment
        );
        Assert.Equal(
            "evidencia.PDF",
            annotation.FileName
        );
        Assert.Equal(
            "application/pdf",
            annotation.ContentType
        );
        Assert.Same(
            fileContent,
            annotation.FileContent
        );
    }

    [Fact]
    public void UnsupportedEvidenceExtensionIsRejected()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            CertificationItemAnnotationPolicy.Normalize(
                new CertificationItemAnnotationRequest(
                    FileName: "evidencia.exe",
                    ContentType: "application/octet-stream",
                    FileContent: new byte[]
                    {
                        1
                    }
                ),
                1024
            ));

        Assert.StartsWith(
            "El tipo de archivo no está permitido",
            exception.Message
        );
    }

    [Fact]
    public void OversizedEvidenceFileIsRejected()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            CertificationItemAnnotationPolicy.Normalize(
                new CertificationItemAnnotationRequest(
                    FileName: "evidencia.pdf",
                    ContentType: "application/pdf",
                    FileContent: new byte[]
                    {
                        1,
                        2
                    }
                ),
                1
            ));

        Assert.StartsWith(
            "El archivo de evidencia supera el máximo permitido",
            exception.Message
        );
    }

    [Fact]
    public void UnsafeContentTypeFallsBackToBinary()
    {
        var annotation = CertificationItemAnnotationPolicy.Normalize(
            new CertificationItemAnnotationRequest(
                FileName: "evidencia.pdf",
                ContentType: "application/pdf\r\nx-header: value",
                FileContent: new byte[]
                {
                    1
                }
            ),
            1024
        );

        Assert.Equal(
            "application/octet-stream",
            annotation.ContentType
        );
    }
}
