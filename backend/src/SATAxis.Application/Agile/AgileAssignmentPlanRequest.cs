using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
namespace SATAxis.Application.Agile;

public sealed record AgileAssignmentPlanRequest(string RowVersion, string? Reason,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? EffectiveAt = null,
    AgileAssignmentValidityChange? Validity = null,
    IReadOnlyList<LogicalAccountRequirementDecision>? LogicalAccountDecisions = null);

public sealed record AgileAssignmentValidityChange(
    string AssignmentMode,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? ValidFrom,
    [property: JsonConverter(typeof(ExactInstantJsonConverter))] DateTimeOffset? ValidTo);
