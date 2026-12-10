using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.AccountDiscovery;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AccountPolicyPreviewRequest
{
    [JsonRequired] public Guid PersonId { get; init; }
    [Required, MaxLength(8192)] public string Expression { get; init; } = "";
    public bool CaseSensitive { get; init; }
    [MaxLength(512)] public IReadOnlyList<string> AccountNames { get; init; } = [];
}
