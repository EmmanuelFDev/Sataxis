using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface IAccessChangeTaskApplicationService
{
    Task<AccessChangeOperationalPage> ListAsync(
        int page,
        int pageSize,
        string? search,
        string? status,
        CancellationToken cancellationToken = default,
        string? sortBy = null,
        string? sortDir = null
    );

    Task<AccessChangeOperationalPage> ListAsync(
        int page,
        int pageSize,
        string? search,
        string? status,
        string? entityType,
        CancellationToken cancellationToken = default,
        string? sortBy = null,
        string? sortDir = null,
        long[]? reportEntityIds = null
    );

    Task<ModelSubmissionReceipt?> FindSubmissionAsync(Guid key, CancellationToken ct)
        => Task.FromResult<ModelSubmissionReceipt?>(null);

    Task<AccessChangeTaskDto?> GetByIdAsync(
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<OperationReasonMode> GetGeneralOperationReasonModeAsync(CancellationToken cancellationToken = default);

    Task<ActionGovernanceSettingsDto> GetActionGovernanceSettingsAsync(
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> UpdateActionGovernanceSettingsAsync(
        PutActionGovernanceSettingsRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> PatchActionGovernanceSettingsAsync(System.Text.Json.JsonElement payload, CancellationToken cancellationToken = default);

    Task<ActionGovernancePolicyDto> CreateActionGovernancePolicyAsync(
        SaveActionGovernancePolicyRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> UpdateActionGovernancePolicyAsync(
        Guid policyId,
        PutActionGovernancePolicyRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> PatchActionGovernancePolicyAsync(Guid policyId, System.Text.Json.JsonElement payload, CancellationToken cancellationToken = default);

    Task<ActionGovernancePolicyDto> ActivateActionGovernancePolicyAsync(
        Guid policyId,
        CancellationToken cancellationToken = default
    );

    Task<ActionGovernancePolicyDto> DeactivateActionGovernancePolicyAsync(
        Guid policyId,
        CancellationToken cancellationToken = default
    );

    Task DeleteActionGovernancePolicyAsync(
        Guid policyId,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<string> ResolveActionExecutionModeAsync(
        string entityType,
        string operationType,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ApproveAsync(
        Guid taskId,
        AccessChangeApprovalDecisionRequest? request = null,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> RejectAsync(
        Guid taskId,
        AccessChangeApprovalDecisionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> PrepareEntityAsync(
        PrepareEntityAccessChangeTaskRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> UpdatePersonByInternalIdAsync(
        long internalPersonId,
        SATAxis.Domain.Entities.Person person,
        CancellationToken cancellationToken = default,
        IReadOnlyList<string>? requestedProperties = null,
        string? operationReason = null,
        string? linkedUserAction = null,
        bool canManageLinkedUser = false
    );

    Task<UseCaseResponse> RevertAsync(
        Guid taskId,
        CancellationToken cancellationToken = default
    );
    Task<UseCaseResponse> RevertAsync(Guid taskId, string? operationReason, CancellationToken cancellationToken)
        => RevertAsync(taskId, cancellationToken);

    Task<UseCaseResponse> ApplyNowAsync(
        AccessChangeTaskSelectionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ScheduleAsync(
        ScheduleAccessChangeTaskRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UseCaseResponse> ValidateRetryApplicationsAsync(ValidateRetryApplicationsRequest request, CancellationToken cancellationToken)
        => Task.FromResult(UseCaseResponse.BadRequest("Este servicio no admite reintentos de aplicación."));

    Task<UseCaseResponse> RetryApplicationAsync(Guid taskId, RetryModelApplicationRequest request, CancellationToken cancellationToken)
        => Task.FromResult(UseCaseResponse.BadRequest("Esta solicitud no admite reintento de aplicación."));

    Task<UseCaseResponse> RetryDispatchAsync(
        Guid taskId,
        CancellationToken cancellationToken = default, string? operationReason = null
    );
}
