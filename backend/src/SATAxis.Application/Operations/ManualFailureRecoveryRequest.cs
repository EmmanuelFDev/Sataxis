namespace SATAxis.Application.Operations;

public sealed record ManualFailureRecoveryRequest(bool ManualExecutionFinished, string Comment, string EvidenceReference);

public sealed record ManualFailureRecoveryApproval(Guid ActorId, string TaskRowVersion, string Comment, string EvidenceReference);
