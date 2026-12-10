namespace SATAxis.Application.Diagnostics;

public sealed record ExternalOperationErrorDiagnostic(
    Guid Id,
    DateTimeOffset OccurredAt,
    string CorrelationId,
    ExternalOperationErrorContext Context,
    IReadOnlyList<ExternalOperationErrorCause> Causes,
    string Trace,
    string StandardError = "",
    string StandardOutput = "",
    int? ExitCode = null,
    bool TimedOut = false);
