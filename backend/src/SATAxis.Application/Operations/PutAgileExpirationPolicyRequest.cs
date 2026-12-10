using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class PutAgileExpirationPolicyRequest : PutRequest
{
    [JsonRequired, Required] public string Policy { get; set; } = string.Empty;
    [JsonRequired, Range(0, 365)] public int NoticeDays { get; set; }
    [JsonRequired, Range(0, 90)] public int GraceDays { get; set; }
}
