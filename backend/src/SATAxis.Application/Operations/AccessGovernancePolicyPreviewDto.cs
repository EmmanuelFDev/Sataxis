using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccessGovernancePolicyPreviewDto(
    bool IsGlobalScope,
    int MatchingTechnicalRoleCount,
    int MatchingTechnicalPermissionCount,
    IReadOnlyList<AccessGovernancePolicyTargetPreviewDto> SampleTargets,
    IReadOnlyList<AccessGovernancePolicyOverlapDto> OverlappingPolicies,
    EffectiveAccessGovernancePolicyDto CurrentGrantRequirements,
    EffectiveAccessGovernancePolicyDto ProposedGrantRequirements,
    EffectiveAccessGovernancePolicyDto CurrentRevokeRequirements,
    EffectiveAccessGovernancePolicyDto ProposedRevokeRequirements,
    IReadOnlyList<AccessGovernancePolicyWarningDto> Warnings
);
