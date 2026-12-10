using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record AutomatedRemediationRequest(
    bool IsDryRun = true,
    Guid? ConnectorId = null,
    string Operation = "",
    string RequestPayloadJson = "{}",
    [property: JsonIgnore] long? InternalExecutionQueueItemId = null,
    [property: JsonIgnore] string ExecutionQueueWorkerName = ""
);
