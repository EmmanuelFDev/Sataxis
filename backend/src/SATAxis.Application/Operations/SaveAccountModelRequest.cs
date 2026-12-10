using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class SaveAccountModelRequest : PutRequest
{
    [JsonRequired, Required, StringLength(450)] public string Username { get; set; } = string.Empty;
    [JsonRequired] public string? Domain { get; set; }
    [JsonRequired] public bool IsPrivileged { get; set; }
    [JsonRequired] public string? Notes { get; set; }
    [JsonRequired, Required, RegularExpression("^(Active|Inactive)$")] public string Status { get; set; } = string.Empty;
    [JsonRequired] public AccountMainSelectionChange? MainAccountChange { get; set; }
    [JsonRequired, Required] public IReadOnlyList<Guid> AddedConnectorIds { get; set; } = [];
    [JsonRequired, Required] public IReadOnlyList<AccountRecipientRemoval> RemovedRecipients { get; set; } = [];
    public PrepareAccountRecipientsRequest? Preparation { get; set; }
}
