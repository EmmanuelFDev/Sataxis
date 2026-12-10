namespace SATAxis.Application.Diagnostics;

public sealed record ExternalOperationErrorCause(
    string Type,
    string Message,
    string NativeCode,
    string NativeState = "",
    string NativeSeverity = "");
