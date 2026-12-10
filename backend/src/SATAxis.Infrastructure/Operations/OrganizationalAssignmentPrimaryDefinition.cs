using SATAxis.Application.Operations;
using System.Text.Json.Serialization;

namespace SATAxis.Infrastructure.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record OrganizationalAssignmentPrimaryDefinition([property: JsonRequired] Guid AssignmentId,
    [property: JsonRequired] OrganizationalAssignmentPrimaryChangeDefinition Change,
    [property: JsonRequired] IReadOnlyList<OrganizationalAssignmentPeriod> Periods);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record OrganizationalAssignmentPrimaryChangeDefinition([property: JsonRequired] DateTimeOffset EffectiveAt)
{
    public MakePrimaryPersonOrganizationalAssignmentRequest ToRequest(string? reason) => new(EffectiveAt, reason);
}
