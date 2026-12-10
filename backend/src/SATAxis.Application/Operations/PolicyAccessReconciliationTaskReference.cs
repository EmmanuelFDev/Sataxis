namespace SATAxis.Application.Operations;

public sealed record PolicyAccessReconciliationTaskReference(
    Guid TaskId,
    string TargetName,
    string Operation,
    string Status,
    bool Created
);
