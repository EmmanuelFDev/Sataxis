namespace SATAxis.Application.Diagnostics;

public interface IExternalOperationErrorDiagnostics
{
    IDisposable UseContext(ExternalOperationErrorContext context);
    Task<T> RunAsync<T>(ExternalOperationErrorContext context, Func<Task<T>> operation,
        IEnumerable<string>? secrets = null, CancellationToken cancellationToken = default);
    Task RunAsync(ExternalOperationErrorContext context, Func<Task> operation,
        IEnumerable<string>? secrets = null, CancellationToken cancellationToken = default);
    Task<ExternalOperationErrorDiagnostic> CaptureAsync(Exception error, ExternalOperationErrorContext context,
        IEnumerable<string>? secrets = null);
    Task<ExternalOperationErrorDiagnostic> CaptureResultAsync(ExternalOperationErrorContext context, string message,
        string standardError = "", string standardOutput = "", int? exitCode = null,
        bool timedOut = false, IEnumerable<string>? secrets = null);
}
