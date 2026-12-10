namespace SATAxis.Application.Abstractions;

public sealed record CompleteExecutionQueueItemRequest(
    bool Success,
    string ResultJson = "{}",
    string ErrorMessage = "",
    bool Retryable = false,
    string ErrorCode = "",
    string UserAction = "",
    string TechnicalDetails = "",
    string WaitingReasonCode = "",
    string WaitingMessage = ""
)
{
    public int? ExpectedAttempt { get; init; }
}
