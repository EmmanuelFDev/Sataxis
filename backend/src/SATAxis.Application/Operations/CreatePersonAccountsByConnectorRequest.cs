using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreatePersonAccountsByConnectorRequest(
    string Username,
    string? Domain,
    Guid FirstConnectorId,
    bool Replicate,
    IReadOnlyList<CreatePersonAccountConnectorDecisionRequest> Decisions,
    bool IsPrivileged,
    string? Notes,
    string Reason,
    bool? IsMainAccount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<Guid>? PreparationApplicationIds = null
);
