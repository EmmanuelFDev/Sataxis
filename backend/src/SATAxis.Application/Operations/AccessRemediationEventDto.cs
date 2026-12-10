namespace SATAxis.Application.Operations;

public sealed record AccessRemediationEventDto(
    long Id,
    DateTimeOffset Timestamp,
    string Action,
    string Actor,
    string Details,
    string Result,
    string EventCode)
{
    public string? ActorPersonName { get; init; }
    public string? ActorAccountDisplayName { get; init; }
    public string? OperationReason { get; init; }
    public string? OperationReasonOrigin { get; init; }
    public string? OperationReasonAuthor { get; init; }
    public string? OperationReasonInitiator { get; init; }
    public string? OperationReasonAuthorPersonName { get; init; }
    public string? OperationReasonInitiatorPersonName { get; init; }
    public string? OperationReasonAuthorAccountDisplayName { get; init; }
    public string? OperationReasonInitiatorAccountDisplayName { get; init; }
}
