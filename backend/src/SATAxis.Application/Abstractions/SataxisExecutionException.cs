namespace SATAxis.Application.Abstractions;

/// <summary>
/// Error operativo conocido que puede informar al motor de colas si un reintento
/// automático tiene posibilidades reales de resolverlo.
/// </summary>
public sealed class SataxisExecutionException : InvalidOperationException
{
    public SataxisExecutionException(
        string errorCode,
        string message,
        bool retryable,
        string userAction = "",
        Exception? innerException = null,
        string resultJson = "",
        string technicalDetails = ""
    )
        : base(message, innerException)
    {
        ErrorCode = string.IsNullOrWhiteSpace(errorCode) ? "SATAXIS_OPERATION_FAILED" : errorCode.Trim();
        Retryable = retryable;
        UserAction = userAction?.Trim() ?? string.Empty;
        ResultJson = resultJson?.Trim() ?? string.Empty;
        TechnicalDetails = technicalDetails?.Trim() ?? string.Empty;
    }

    public string ErrorCode { get; }
    public bool Retryable { get; }
    public string UserAction { get; }
    public string ResultJson { get; }
    public string TechnicalDetails { get; }
}
