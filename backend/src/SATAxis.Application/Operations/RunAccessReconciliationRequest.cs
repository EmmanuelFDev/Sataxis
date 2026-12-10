using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record RunAccessReconciliationRequest(
    Guid? SecurityMatrixId = null,
    Guid? SecurityMatrixVersionId = null,
    Guid? ConnectorRunId = null
);
