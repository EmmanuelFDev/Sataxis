namespace SATAxis.Application.Certification;

public interface ICertificationPdfRenderer
{
    Task<byte[]> RenderAsync(CertificationRunPdfDocument document, CancellationToken cancellationToken);
}
