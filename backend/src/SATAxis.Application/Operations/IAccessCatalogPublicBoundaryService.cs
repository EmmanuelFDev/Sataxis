using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface IAccessCatalogPublicBoundaryService
{
    Task<UseCaseResponse?> ValidateSoDRuleScopeAsync(SoDRule rule, CancellationToken cancellationToken = default);

    Task<PagedResult<AccessPolicyExceptionResponse>> ListExceptionsByVisibleStatusAsync(
        PagedRequest request, CancellationToken cancellationToken = default);

    Task<OperationResult<Account>> ResolveAsync(
        SaveAccountRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccountResponse> ToResponseAsync(
        Account entity,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<AccountResponse>> ToResponsesAsync(
        IReadOnlyCollection<Account> entities,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<AccountGovernedStateDto>> GetAccountGovernedStatesAsync(
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken cancellationToken = default
    );

    Task<AccountGovernedDetailStateDto?> GetAccountGovernedDetailAsync(
        Guid accountId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<AccountGovernedDetailStateDto>?> GetPersonAccountGovernedDetailsAsync(
        Guid personId,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<TechnicalPlatform>> ResolveAsync(
        SaveTechnicalPlatformRequest request,
        CancellationToken cancellationToken = default
    );

    Task<TechnicalPlatformResponse> ToResponseAsync(
        TechnicalPlatform entity,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<TechnicalPlatformResponse>> ToResponsesAsync(
        IReadOnlyCollection<TechnicalPlatform> entities,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<TechnicalRole>> ResolveAsync(
        SaveTechnicalRoleRequest request,
        CancellationToken cancellationToken = default
    );

    Task<TechnicalRoleResponse> ToResponseAsync(
        TechnicalRole entity,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<TechnicalRoleResponse>> ToResponsesAsync(
        IReadOnlyCollection<TechnicalRole> entities,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<TechnicalPermission>> ResolveAsync(
        SaveTechnicalPermissionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<TechnicalPermissionResponse> ToResponseAsync(
        TechnicalPermission entity,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<TechnicalPermissionResponse>> ToResponsesAsync(
        IReadOnlyCollection<TechnicalPermission> entities,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<SoDRule>> ResolveAsync(
        SaveSoDRuleRequest request,
        CancellationToken cancellationToken = default
    );

    Task<SoDRuleResponse> ToResponseAsync(
        SoDRule entity,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<SoDRuleResponse>> ToResponsesAsync(
        IReadOnlyCollection<SoDRule> entities,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<AccessGovernancePolicy>> ResolveAsync(
        SaveAccessGovernancePolicyRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessGovernancePolicyResponse> ToResponseAsync(
        AccessGovernancePolicy entity,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<AccessGovernancePolicyResponse>> ToResponsesAsync(
        IReadOnlyCollection<AccessGovernancePolicy> entities,
        CancellationToken cancellationToken = default
    );

    Task<AccessDeviationResponse> ToResponseAsync(
        AccessDeviation entity,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<AccessDeviationResponse>> ToResponsesAsync(
        IReadOnlyCollection<AccessDeviation> entities,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<AccessPolicyException>> ResolveAsync(
        SaveAccessPolicyExceptionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<AccessPolicyExceptionResponse> ToResponseAsync(
        AccessPolicyException entity,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<AccessPolicyExceptionResponse>> ToResponsesAsync(
        IReadOnlyCollection<AccessPolicyException> entities,
        CancellationToken cancellationToken = default
    );

    Task<OperationResult<SoDViolation>> ResolveAsync(
        SaveSoDViolationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<SoDViolationResponse> ToResponseAsync(
        SoDViolation entity,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<SoDViolationResponse>> ToResponsesAsync(
        IReadOnlyCollection<SoDViolation> entities,
        CancellationToken cancellationToken = default
    );

    Task<AccessImpactResultResponse> ToResponseAsync(
        AccessImpactResultDto result,
        CancellationToken cancellationToken = default
    );

    Task<AccountTechnicalPermissionAssignmentResponse> ToResponseAsync(
        AccountTechnicalPermissionAssignment entity,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<AccountTechnicalPermissionAssignmentResponse>> ToResponsesAsync(
        IReadOnlyCollection<AccountTechnicalPermissionAssignment> entities,
        CancellationToken cancellationToken = default
    );

    Task<AccountTechnicalRoleAssignmentResponse> ToResponseAsync(
        AccountTechnicalRoleAssignment entity,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<AccountTechnicalRoleAssignmentResponse>> ToResponsesAsync(
        IReadOnlyCollection<AccountTechnicalRoleAssignment> entities,
        CancellationToken cancellationToken = default
    );

}
