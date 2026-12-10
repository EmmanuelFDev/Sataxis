namespace SATAxis.Application.Operations;

public sealed record OperationReasonPrompt(string Mode, bool RequiredByApproval)
{
    public ApprovalPreviewDto? ApprovalPreview { get; init; }
}
