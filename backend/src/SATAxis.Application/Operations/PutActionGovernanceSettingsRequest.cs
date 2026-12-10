using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutActionGovernanceSettingsRequest : PutRequest
{
    [JsonRequired] public bool AllowRequesterSelfApproval { get; set; }
}
