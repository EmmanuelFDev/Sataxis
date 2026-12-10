using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public sealed record CancelOrganizationalPlanRequest(string RowVersion, string Reason,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? EffectiveAt = null,
    IReadOnlyList<LogicalAccountRequirementDecision>? LogicalAccountDecisions = null);
