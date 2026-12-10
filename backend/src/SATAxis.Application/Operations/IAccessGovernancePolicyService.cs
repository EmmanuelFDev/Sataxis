using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface IAccessGovernancePolicyService
{
    Task<EffectiveAccessGovernancePolicyDto> ResolveForTechnicalRoleAsync(
        Guid technicalRoleId,
        string operation,
        CancellationToken cancellationToken = default
    );

    Task<EffectiveAccessGovernancePolicyDto> ResolveForTechnicalRoleAsync(
        long technicalRoleId,
        string operation,
        CancellationToken cancellationToken = default
    );

    Task<EffectiveAccessGovernancePolicyDto> ResolveForTechnicalPermissionAsync(
        Guid technicalPermissionId,
        string operation,
        CancellationToken cancellationToken = default
    );

    Task<EffectiveAccessGovernancePolicyDto> ResolveForTechnicalPermissionAsync(
        long technicalPermissionId,
        string operation,
        CancellationToken cancellationToken = default
    );

    Task<AccessGovernancePolicyPreviewDto> PreviewAsync(
        AccessGovernancePolicy policy,
        long? excludedPolicyInternalId = null,
        CancellationToken cancellationToken = default
    );

    Task<AccessGovernancePolicy> CreateAsync(
        AccessGovernancePolicy policy,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<UseCaseResponse> UpdateAsync(Guid id, PutAccessGovernancePolicyRequest request, CancellationToken cancellationToken = default);
    Task<UseCaseResponse> PatchAsync(Guid id, System.Text.Json.JsonElement payload, CancellationToken cancellationToken = default);

    Task<AccessGovernancePolicy?> ActivateByInternalIdAsync(
        long internalId,
        bool confirmGlobalScope,
        CancellationToken cancellationToken = default
    );

    Task<AccessGovernancePolicy?> DeactivateByInternalIdAsync(
        long internalId,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteByInternalIdAsync(
        long internalId,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    );

    Task<IReadOnlyList<AccessGovernancePolicyCatalogItemDto>> SearchTechnicalRolesAsync(
        string? search,
        Guid? technicalPlatformId,
        Guid? businessApplicationId,
        string? connectorType,
        Guid? connectorId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<AccessGovernancePolicyCatalogItemDto>> SearchTechnicalPermissionsAsync(
        string? search,
        Guid? technicalPlatformId,
        Guid? businessApplicationId,
        string? connectorType,
        Guid? connectorId,
        string? technicalAction,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<string>> SearchTechnicalActionsAsync(
        Guid? technicalPlatformId,
        Guid? businessApplicationId,
        string? connectorType,
        Guid? connectorId,
        CancellationToken cancellationToken = default,
        string? minimumCriticality = null
    );
}
