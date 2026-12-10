using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccessImpactResultResponse(
    bool Success,
    string Message,
    IReadOnlyList<AccessImpactOperationResponse> Operations,
    IReadOnlyDictionary<string, object?> Details,
    PolicyAccessReconciliationResult? Reconciliation = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    AccessChangeTaskDto? ModelChangeTask = null
);
