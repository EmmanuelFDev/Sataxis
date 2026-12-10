using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace SATAxis.Api.Security;

/// <summary>
/// Redacción centralizada de secretos antes de persistir trazas, auditoría o diagnósticos.
/// No reemplaza la protección criptográfica de la configuración; evita que credenciales,
/// tokens y cadenas de conexión terminen en logs operativos.
/// </summary>
public static partial class SensitiveDataRedactor
{
    private const string Redacted = "[REDACTED]";
    private const int DefaultMaximumLength = 8_192;

    private static readonly HashSet<string> SensitiveKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "password", "passwd", "pwd", "secret", "clientsecret", "client_secret",
        "token", "accesstoken", "access_token", "refreshtoken", "refresh_token",
        "authorization", "apikey", "api_key", "subscriptionkey", "subscription_key",
        "connectionstring", "connection_string", "bindpassword", "bind_password",
        "smtppassword", "smtp_password", "workerpassword", "worker_password",
        "seedpassword", "seed_password", "jwt", "jwtsecret", "jwt_secret"
    };

    /// <summary>Compatibilidad semántica para consumidores de diagnóstico existentes.</summary>
    public static string Redact(
        string? value,
        int maximumLength = DefaultMaximumLength
    )
    {
        return RedactText(value, maximumLength);
    }

    /// <summary>
    /// Devuelve solamente los nombres de parámetros no sensibles. No persiste valores de query,
    /// evitando registrar identificadores, correos u otros datos personales por accidente.
    /// </summary>
    public static string SafeQueryKeySummary(
        IQueryCollection query
    )
    {
        if (query.Count == 0)
        {
            return string.Empty;
        }

        var safeKeys = query.Keys
            .Where(key => !IsSensitiveKey(key))
            .Select(key => key.Trim())
            .Where(key => key.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(key => key, StringComparer.OrdinalIgnoreCase)
            .Take(30)
            .ToArray();

        return safeKeys.Length == 0
            ? "[solo parámetros sensibles]"
            : string.Join(',', safeKeys);
    }

    public static string RedactQueryString(
        HttpRequest request
    )
    {
        if (!request.QueryString.HasValue || request.Query.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder("?");
        var first = true;
        foreach (var pair in request.Query.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!first)
            {
                builder.Append('&');
            }
            first = false;
            builder.Append(Uri.EscapeDataString(pair.Key));
            builder.Append('=');
            builder.Append(Uri.EscapeDataString(IsSensitiveKey(pair.Key)
                ? Redacted
                : JoinSafeValues(pair.Value)));
        }

        return Truncate(builder.ToString(), DefaultMaximumLength);
    }

    public static string RedactText(
        string? value,
        int maximumLength = DefaultMaximumLength
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }
        var result = value;

        result = BearerTokenRegex().Replace(result, "Bearer " + Redacted);
        result = JwtRegex().Replace(result, Redacted);
        result = ConnectionStringPasswordRegex().Replace(result, match => $"{match.Groups[1].Value}{Redacted}");
        result = JsonSecretRegex().Replace(result, match => $"{match.Groups[1].Value}\"{Redacted}\"");
        result = KeyValueSecretRegex().Replace(result, match => $"{match.Groups[1].Value}{Redacted}");

        return Truncate(result, Math.Clamp(maximumLength, 256, 128_000));
    }

    public static bool IsSensitiveKey(
        string? key
    )
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }
        var normalized = new string(key.Where(char.IsLetterOrDigit).ToArray());
        if (SensitiveKeys.Contains(normalized))
        {
            return true;
        }
        return normalized.EndsWith("password", StringComparison.OrdinalIgnoreCase)
               || normalized.EndsWith("secret", StringComparison.OrdinalIgnoreCase)
               || normalized.EndsWith("token", StringComparison.OrdinalIgnoreCase)
               || normalized.EndsWith("apikey", StringComparison.OrdinalIgnoreCase)
               || normalized.Contains("connectionstring", StringComparison.OrdinalIgnoreCase);
    }

    private static string JoinSafeValues(
        StringValues values
    )
    {
        return RedactText(string.Join(',', values.ToArray()), 2_048);
    }

    private static string Truncate(
        string value,
        int maximumLength
    )
    {
        return value.Length <= maximumLength ? value : value[..maximumLength] + "…[TRUNCATED]";
    }

    [GeneratedRegex(@"(?i)\bBearer\s+[A-Za-z0-9\-._~+/]+=*", RegexOptions.CultureInvariant)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"(?i)(\b(?:Password|Pwd)\s*=\s*)[^;\r\n]+", RegexOptions.CultureInvariant)]
    private static partial Regex ConnectionStringPasswordRegex();

    [GeneratedRegex("(?i)(\"(?:password|passwd|pwd|secret|clientSecret|client_secret|token|accessToken|access_token|refreshToken|refresh_token|authorization|apiKey|api_key|connectionString|connection_string|bindPassword|smtpPassword|workerPassword|seedPassword|jwtSecret)\"\\s*:\\s*)\"(?:\\\\.|[^\"])*\"", RegexOptions.CultureInvariant)]
    private static partial Regex JsonSecretRegex();

    [GeneratedRegex(@"(?i)(\b(?:password|passwd|pwd|secret|clientSecret|client_secret|token|accessToken|access_token|refreshToken|refresh_token|authorization|apiKey|api_key|connectionString|connection_string|bindPassword|smtpPassword|workerPassword|seedPassword|jwtSecret)\s*[=:]\s*)[^\s,;|&]+", RegexOptions.CultureInvariant)]
    private static partial Regex KeyValueSecretRegex();
}
