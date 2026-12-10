using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.AccountDiscovery;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class ChangeMainAccountRequest : PutRequest
{
    [JsonRequired]
    public Guid AccountId { get; init; }

    [JsonRequired]
    public bool IsMainAccount { get; init; }

    [JsonRequired]
    public Guid? CurrentMainAccountId { get; init; }

    [JsonRequired]
    public Guid? CurrentMainAccountRevision { get; init; }

}
