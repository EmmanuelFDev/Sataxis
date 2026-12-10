using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public sealed record ApprovalPreviewDto(IReadOnlyList<ApprovalFlowPreviewDto> Flows)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<LogicalAccountRequirementPreviewDto>? LogicalAccountRequirements { get; init; }
}

public sealed record ApprovalFlowPreviewDto(string Operation, string Policy, int ConfiguredLevelCount,
    int? RequiredDecisionCount, bool AllowMultipleFunctions, string? Issue,
    IReadOnlyList<ApprovalAssigneePreviewDto> Assignees)
{
    public SATAxis.Domain.Entities.ApprovalResolutionDiagnostic? ResolutionDiagnostic { get; init; }
}

public sealed record ApprovalAssigneePreviewDto(int Level, string Label, string? Username, string? PersonName, string? Group)
{
    public bool IsAlternative { get; init; }
}
