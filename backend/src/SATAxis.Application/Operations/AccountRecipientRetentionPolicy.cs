using System.Text.Json;

namespace SATAxis.Application.Operations;

/// <summary>Controla la selección receptora; nunca autoriza conservar permisos.</summary>
public static class AccountRecipientRetentionPolicy
{
    public const string ParameterKey = "AccountRecipientRetention.Mode";
    public const string ConfigurationKey = "recipientRetentionMode";
    public const string Retire = "Retire";
    public const string Keep = "Keep";
    public const string Inherit = "Inherit";

    public static bool IsGlobalMode(string? mode) => mode is Retire or Keep;
    public static bool IsConnectorMode(string? mode) => mode is Inherit or Retire or Keep;

    public static string ReadConnectorMode(string configurationJson)
    {
        try
        {
            using var document = JsonDocument.Parse(configurationJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return "";
            if (!document.RootElement.TryGetProperty(ConfigurationKey, out var value)) return Inherit;
            return value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
        }
        catch (JsonException) { return ""; }
    }

    public static RecipientRetentionPolicyState Resolve(string configuredMode, RecipientRetentionDefaults defaults)
    {
        var valid = IsConnectorMode(configuredMode) && (configuredMode != Inherit || defaults.IsValid);
        return new(configuredMode, defaults.Mode,
            valid ? configuredMode == Inherit ? defaults.Mode : configuredMode : null,
            configuredMode == Inherit ? "General" : "Connector", defaults.Version,
            valid ? null : "La configuración de conservación de vínculos no es válida. Revísela antes de retirar vínculos.");
    }
}
