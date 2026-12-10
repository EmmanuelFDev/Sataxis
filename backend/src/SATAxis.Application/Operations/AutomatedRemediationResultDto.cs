using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record AutomatedRemediationResultDto(
    [property: JsonIgnore] long InternalExecutionId,
    bool IsDryRun,
    string Status,
    string ResultJson,
    string ErrorMessage
);
