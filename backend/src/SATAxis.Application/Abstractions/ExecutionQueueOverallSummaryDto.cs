namespace SATAxis.Application.Abstractions;

public sealed record ExecutionQueueOverallSummaryDto(
    string Status,
    bool IsTerminal,
    int ProgressPercent,
    int ProgressCurrent,
    int ProgressTotal,
    string ProgressMessage
);
