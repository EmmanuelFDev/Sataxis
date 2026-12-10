namespace SATAxis.Application.Operations;

public sealed record AccessChangeTaskDecisionCapabilityDto(
    bool CanApprove,
    bool CanReject,
    string BlockReason,
    bool CanSchedule = false,
    string ScheduleBlockReason = "",
    bool CanApply = false,
    string ApplyBlockReason = "",
    bool CanRevert = false,
    string RevertBlockReason = "",
    bool CanRetryDispatch = false,
    string RetryDispatchBlockReason = "",
    bool CanExtendExpiration = false,
    string ExtendExpirationBlockReason = "",
    bool CanAcknowledgeExpiration = false,
    string AcknowledgeExpirationBlockReason = "",
    string? ExtendExpirationReasonMode = null
);
