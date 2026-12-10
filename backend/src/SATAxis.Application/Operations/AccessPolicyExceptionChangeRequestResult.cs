namespace SATAxis.Application.Operations;

public sealed record AccessPolicyExceptionChangeRequestResult(
    Guid Id,
    Guid TaskId,
    string OperationType,
    string Status,
    DateTimeOffset ExpiresAt
);
