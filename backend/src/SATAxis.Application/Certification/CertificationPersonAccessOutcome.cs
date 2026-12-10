namespace SATAxis.Application.Certification;

public sealed record CertificationPersonAccessOutcome(
    string? ComparisonResult,
    string EvaluationReasonCode = "",
    string AccessKind = CertificationAccessKinds.TechnicalPermission
);
