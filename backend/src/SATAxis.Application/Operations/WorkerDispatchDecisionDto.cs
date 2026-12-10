using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

public sealed record WorkerDispatchDecisionDto(
    [property: JsonPropertyName("group")] string Group,
    [property: JsonPropertyName("mode")] string Mode,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("blockReason")] string BlockReason,
    [property: JsonPropertyName("policy")] string Policy,
    [property: JsonPropertyName("approvalCount")] int ApprovalCount,
    [property: JsonPropertyName("requiredApprovalCount")] int RequiredApprovalCount,
    [property: JsonPropertyName("decidedAt")] DateTimeOffset? DecidedAt,
    [property: JsonPropertyName("canRetry")] bool CanRetry
);
