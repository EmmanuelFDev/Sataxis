namespace SATAxis.Application.Operations;

public sealed record AccessPolicyExceptionChangeContext(
    string Source,
    IReadOnlyList<long>? AccessRemediationTaskIds = null,
    IReadOnlyList<long>? AccessDeviationIds = null,
    string? EvidenceReference = null
);
