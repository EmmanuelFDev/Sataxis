namespace SATAxis.Application.Batch;

public sealed record ScheduledJobExecutionResult(
    bool Success,
    long? ScheduledJobId,
    long RunId,
    string RunNumber,
    string ReportCode,
    string Status
);
