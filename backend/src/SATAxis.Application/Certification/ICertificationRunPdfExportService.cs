namespace SATAxis.Application.Certification;

public interface ICertificationRunPdfExportService
{
    Task<CertificationRunPdfExportResult?> RequestAsync(Guid runId, CertificationRunPdfRequest request, CancellationToken cancellationToken);
    Task<CertificationRunPdfExportResult?> FindAsync(Guid runId, Guid requestId, CancellationToken cancellationToken);
    Task GenerateAsync(Guid reportId, Guid queueItemId, Func<CancellationToken, Task> ensureCanContinue, CancellationToken cancellationToken);
}
