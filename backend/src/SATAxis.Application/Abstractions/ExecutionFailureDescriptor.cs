namespace SATAxis.Application.Abstractions;

public sealed record ExecutionFailureDescriptor(
    string ErrorCode,
    string Summary,
    bool Retryable,
    string UserAction,
    string TechnicalDetails,
    string ResultJson = ""
);
