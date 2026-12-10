using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SATAxis.Domain.Entities;

/// <summary>Identidad estable de un acceso personalizado. El ámbito vacío identifica sólo el destino sin ámbito.</summary>
public static class SqlCustomAccessIdentity
{
    public static string Normalize(string? value) => value?.Trim() ?? string.Empty;

    public static string NormalizeReference(string? value)
    {
        var reference = Normalize(value);
        return reference.StartsWith("SQL:", StringComparison.OrdinalIgnoreCase)
            ? reference[4..].Trim()
            : reference;
    }

    public static bool ScopeEquals(string? left, string? right) =>
        string.Equals(Normalize(left), Normalize(right), StringComparison.OrdinalIgnoreCase);

    public static bool MatchesReference(TechnicalAccessResource resource, string? reference, string? type, string? scope)
        => string.Equals(resource.ExternalReferenceType, type, StringComparison.OrdinalIgnoreCase)
            && ScopeEquals(resource.ExternalScope, scope)
            && string.Equals(NormalizeReference(resource.ExternalReference), Normalize(reference),
                StringComparison.OrdinalIgnoreCase);

    public static string Resolve(string database, string reference, string? scope)
    {
        // JSON distingue separadores y longitudes; el digest conserva el límite de 512 caracteres.
        var parts = new[] { database, reference, scope }.Select(value => Normalize(value).ToUpperInvariant());
        return "SQLCUSTOM:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(parts))));
    }
}
