using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record QueueAccessRemediationRequest(
    string? OperationReason = null
);
