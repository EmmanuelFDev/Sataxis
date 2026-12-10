using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record ActionGovernanceSettingsDto(
    bool AllowRequesterSelfApproval,
    bool CurrentSysUserCanApprove,
    int EligibleApproverCount,
    IReadOnlyList<ActionExecutionPolicyDto> ActionPolicies,
    IReadOnlyList<ActionGovernancePolicyDto> Policies,
    GovernanceCurrentSysUserDto CurrentSysUser
)
{
    public byte[] RowVersion { get; init; } = [];
    public string GeneralOperationReasonMode { get; init; } = nameof(OperationReasonMode.Optional);
}
