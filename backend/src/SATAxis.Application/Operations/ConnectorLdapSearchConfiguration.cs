using System.Text.Json;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public static class ConnectorLdapSearchConfiguration
{
    public const string UserFilter = "(&(objectCategory=person)(objectClass=user))";
    private static readonly string[] BaseDnKeys = ["baseDn", "searchBaseDn", "searchBase"];

    public static string ResolveBaseDn(Connector connector, string? legacyBaseDn = null)
        // El DN anterior sigue operativo hasta guardar el perfil. Un DN propio vacío no hereda otro alcance.
        => ReadBaseDn(connector.OperationalConfigurationJson)
           ?? legacyBaseDn
           ?? ReadBaseDn(connector.TechnicalConnection?.ConfigurationJson)
           ?? "";

    public static void Apply(Connector connector, Dictionary<string, string> configuration)
    {
        if (connector.TechnicalConnection.Type != TechnicalConnectionTypes.ActiveDirectoryLdap) return;
        var legacyBaseDn = BaseDnKeys.Select(key => configuration.GetValueOrDefault(key))
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        var baseDn = ResolveBaseDn(connector, legacyBaseDn);
        foreach (var key in BaseDnKeys) configuration.Remove(key);
        configuration["baseDn"] = baseDn;
        configuration["userFilter"] = UserFilter;
    }

    private static string? ReadBaseDn(string? json)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        foreach (var key in BaseDnKeys)
        {
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (!property.Name.Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
                if (property.Value.ValueKind == JsonValueKind.String) return property.Value.GetString()!.Trim();
                if (property.Value.ValueKind == JsonValueKind.Null) return "";
                throw new InvalidOperationException("La Base de búsqueda (DN) del Conector debe ser texto.");
            }
        }
        return null;
    }
}
