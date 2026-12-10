using System.Text.Json;
using System.Text.Json.Nodes;

namespace SATAxis.Application.Operations;

public sealed record RecipientRetentionReviewCheckpoint(
    Guid RequestId, long[] ConnectorIds, long MaximumRecipientId, long Cursor = 0,
    int Reviewed = 0, int Retired = 0, int Retained = 0, int PendingVerification = 0, int Total = 0, int Failed = 0, int Omitted = 0)
{
    public const string PropertyName = "recipientRetentionReviewCheckpoint";

    public static RecipientRetentionReviewCheckpoint? Read(string json)
    {
        var root = JsonNode.Parse(json)?.AsObject();
        if (root?[PropertyName] is not { } value) return null;
        var result = value.Deserialize<RecipientRetentionReviewCheckpoint>();
        if (result is null || result.RequestId == Guid.Empty || result.ConnectorIds is null
            || result.ConnectorIds.Any(id => id <= 0) || result.MaximumRecipientId < 0
            || result.Cursor < 0 || result.Cursor > result.MaximumRecipientId)
            throw new InvalidOperationException("El alcance de la revisión de vínculos no es válido.");
        return result;
    }

    public string Write(string json)
    {
        var root = JsonNode.Parse(json)?.AsObject() ?? new JsonObject();
        root[PropertyName] = JsonSerializer.SerializeToNode(this);
        return root.ToJsonString();
    }
}
