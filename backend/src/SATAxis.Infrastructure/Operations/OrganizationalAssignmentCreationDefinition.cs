using SATAxis.Application.Operations;
using System.Text.Json.Serialization;

namespace SATAxis.Infrastructure.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record OrganizationalAssignmentCreationDefinition([property: JsonRequired] OrganizationalAssignmentDefinition Assignment,
    IReadOnlyList<AcceptedLogicalAccountDecision>? LogicalAccountDecisions = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record OrganizationalAssignmentDefinition([property: JsonRequired] Guid PersonId,
    [property: JsonRequired] Guid OrganizationUnitPositionId, [property: JsonRequired] bool IsPrimary,
    [property: JsonRequired] DateTimeOffset ValidFrom, [property: JsonRequired] DateTimeOffset? ValidTo, AccessExclusionSelection? Exclusions = null)
{
    public static OrganizationalAssignmentDefinition From(CreatePersonOrganizationalAssignmentRequest value) =>
        new(value.PersonId, value.OrganizationUnitPositionId, value.IsPrimary, value.ValidFrom, value.ValidTo, value.Exclusions);
    public CreatePersonOrganizationalAssignmentRequest ToRequest() =>
        new(PersonId, OrganizationUnitPositionId, IsPrimary, ValidFrom, ValidTo, Exclusions: Exclusions);
}
