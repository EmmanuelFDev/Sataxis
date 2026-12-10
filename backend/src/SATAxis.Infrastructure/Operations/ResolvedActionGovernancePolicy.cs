using SATAxis.Domain.Entities;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations;

internal sealed record ResolvedActionGovernancePolicy(
    Guid? PolicyId,
    string ExecutionMode,
    int RequiredApprovalCount,
    bool AllowRequesterSelfApproval,
    string PolicyName = "Sin política de acción aplicable",
    IReadOnlyList<ApprovalLevelDefinition>? ApprovalLevels = null,
    string? PolicyRowVersion = null,
    ActionOperationReasonMode ReasonMode = ActionOperationReasonMode.Inherit);
