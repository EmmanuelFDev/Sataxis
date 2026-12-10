using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record AccessImpactResultDto(
    bool Success,
    string Message,
    IReadOnlyList<AccessImpactOperationDto> Operations,
    IReadOnlyDictionary<string, object?> Details,
    PolicyAccessReconciliationResult? Reconciliation = null,
    AccessChangeTaskDto? ModelChangeTask = null
);
