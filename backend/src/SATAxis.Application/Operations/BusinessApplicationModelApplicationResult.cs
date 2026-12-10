namespace SATAxis.Application.Operations;

public sealed record BusinessApplicationModelApplicationResult(IReadOnlyList<long> PersonIds,
    PolicyAccessReconciliationScope ReconciliationScope);
