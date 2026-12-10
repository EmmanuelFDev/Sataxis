namespace SATAxis.Application.Abstractions;

public interface IReportArtifactStore
{
    Task<string> WriteAsync(
        Guid reportId,
        string format,
        Func<Stream, CancellationToken, Task> write,
        CancellationToken cancellationToken = default)
        => throw new NotSupportedException("El almacenamiento no admite escritura secuencial de reportes.");

    Task<string> WriteAsync(
        Guid reportId,
        string format,
        string content,
        CancellationToken cancellationToken = default);

    Task<Stream?> OpenReadAsync(
        string reference,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(string reference, CancellationToken cancellationToken = default);
}
