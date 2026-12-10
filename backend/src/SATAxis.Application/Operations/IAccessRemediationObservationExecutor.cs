namespace SATAxis.Application.Operations;

public interface IAccessRemediationObservationExecutor
{
    Task<AccessRemediationObservationResult> ObserveAsync(long executionId, string workerName, CancellationToken cancellationToken = default);
}
