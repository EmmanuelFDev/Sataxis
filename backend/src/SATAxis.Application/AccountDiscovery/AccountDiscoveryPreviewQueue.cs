using System.Text.Json;
using SATAxis.Application.Auth;

namespace SATAxis.Application.AccountDiscovery;

public static class AccountDiscoveryPreviewQueue
{
    public const string OperationVariant = "AccountDiscoveryPreview";

    public static IReadOnlyList<string> RequiredPermissions { get; } = Array.AsReadOnly(new[]
    {
        AccountPermissions.Read, AccountPermissions.PreviewDiscovery, ConnectorPermissions.Read,
        ConnectorPermissions.PreviewData, PersonPermissions.Read
    });

    public static bool Matches(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return false;
        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("operationVariant", out var variant)
                && variant.ValueKind == JsonValueKind.String && variant.GetString() == OperationVariant;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
