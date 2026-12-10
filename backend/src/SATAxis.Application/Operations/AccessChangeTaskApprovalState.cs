using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SATAxis.Application.Operations;

public static class AccessChangeTaskApprovalState
{
    public static string ComputePayloadHash(
        string? payloadJson
    )
    {
        var normalized = NormalizePayload(payloadJson);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }

    public static bool PayloadsEquivalent(
        string? currentPayloadJson,
        string? incomingPayloadJson
    )
    {
        var current = NormalizePayload(currentPayloadJson);
        var incoming = NormalizePayload(incomingPayloadJson);

        try
        {
            return JsonNode.DeepEquals(JsonNode.Parse(current), JsonNode.Parse(incoming));
        }
        catch
        {
            return string.Equals(current, incoming, StringComparison.Ordinal);
        }
    }

    private static string NormalizePayload(
        string? payloadJson
    )
    {
        var text = string.IsNullOrWhiteSpace(payloadJson) ? "{}" : payloadJson.Trim();
        if (!text.Contains("\"" + Notifications.OrganizationalNoticeContext.PayloadKey + "\"", StringComparison.Ordinal)
            && !text.Contains("\"" + Notifications.OrganizationalNoticeContext.ProposalPayloadKey + "\"", StringComparison.Ordinal)) return text;
        try
        {
            if (JsonNode.Parse(text) is not JsonObject payload) return text;
            // Son datos informativos del servidor, no una modificación del cambio aprobado.
            var removed = payload.Remove(Notifications.OrganizationalNoticeContext.PayloadKey);
            removed |= payload.Remove(Notifications.OrganizationalNoticeContext.ProposalPayloadKey);
            return removed ? payload.ToJsonString() : text;
        }
        catch (JsonException) { return text; }
    }
}
