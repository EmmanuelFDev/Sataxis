using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ResolveDeferredLogicalAccountRequirementRequest(
    LogicalAccountRequirementDecision Decision);
