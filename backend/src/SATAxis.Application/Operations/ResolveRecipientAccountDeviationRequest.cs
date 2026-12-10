using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class ResolveRecipientAccountDeviationRequest : PutRequest
{
    [JsonConstructor]
    public ResolveRecipientAccountDeviationRequest(Guid accountId, string? operationReason)
    {
        AccountId = accountId;
        OperationReason = operationReason;
    }
    [JsonRequired] public Guid AccountId { get; init; }
}
