namespace SATAxis.Application.Operations;

public sealed record ExecutionQueueRetryResultDto(int Accepted, int Skipped, IReadOnlyList<string> Messages);
