namespace SATAxis.Application.Operations;

/// <summary>Autoriza comandos manuales completos mediante el gobierno de modelo existente.</summary>
public interface IManualBusinessActionService
{
    Task<OperationReasonPrompt> PreviewRemediationReasonAsync(CreateAccessRemediationRequest request,
        CancellationToken cancellationToken = default, Guid? requester = null);
    Task<AccessRemediationRequestResult> RequestRemediationAsync(CreateAccessRemediationRequest request, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> RequestDeviationDecisionAsync(Guid id, string operation, AccessDeviationActionRequest request, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> RequestPersonSynchronizationAsync(Guid personId, string reason, AccountAccessSynchronizationSelection selection, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> PreviewPersonSynchronizationAsync(Guid personId, AccountAccessSynchronizationSelection selection, Guid requester, CancellationToken ct);
    Task<UseCaseResponse> RequestAccountSynchronizationAsync(Guid personId, Guid accountId, Guid? applicationId, Guid? connectorId, string reason, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> PreviewAccountSynchronizationAsync(Guid personId, Guid accountId, Guid? applicationId, Guid? connectorId, Guid requester, CancellationToken ct);
    Task<ScheduledJobRunDto?> RequestJobExecutionAsync(Guid jobId, CancellationToken cancellationToken = default, string? operationReason = null);
    Task<ManualBusinessActionExecutionResult> ApplyByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default);
}
