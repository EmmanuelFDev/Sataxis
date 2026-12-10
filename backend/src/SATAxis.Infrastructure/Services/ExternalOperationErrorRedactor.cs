using System.Text.RegularExpressions;

namespace SATAxis.Infrastructure.Services;

internal static partial class ExternalOperationErrorRedactor
{
    internal static string Redact(string? text, IEnumerable<string>? secrets = null)
    {
        var result = text ?? string.Empty;
        foreach (var secret in (secrets ?? []).Where(value => !string.IsNullOrEmpty(value)).Distinct().OrderByDescending(value => value.Length))
            result = result.Replace(secret, "[REDACTED]", StringComparison.Ordinal);
        result = Bearer().Replace(result, "Bearer [REDACTED]");
        result = Jwt().Replace(result, "[REDACTED]");
        result = Protected().Replace(result, "[REDACTED]");
        result = JsonSecret().Replace(result, "$1\"[REDACTED]\"");
        result = SecretAssignment().Replace(result, "$1[REDACTED]");
        return result;
    }

    internal static IEnumerable<string> Secrets(IReadOnlyDictionary<string, string> values)
        => values.Where(pair => IsSensitiveKey(pair.Key)).Select(pair => pair.Value);

    internal static IEnumerable<string> Secrets(IReadOnlyDictionary<string, object?> values)
        => values.Where(pair => IsSensitiveKey(pair.Key)).Select(pair => Convert.ToString(pair.Value) ?? string.Empty);

    internal static bool IsSensitiveKey(string key)
    {
        var normalized = new string(key.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        return new[] { "password", "passwd", "pwd", "secret", "token", "authorization", "apikey", "accesskey", "privatekey",
            "credential", "connectionstring", "dsn", "subscriptionkey", "ciphertext", "encryptedvalue", "protectedvalue" }
            .Any(normalized.Contains);
    }

    [GeneratedRegex(@"(?i)\bBearer\s+[A-Za-z0-9\-._~+/]+=*")]
    private static partial Regex Bearer();
    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b")]
    private static partial Regex Jwt();
    [GeneratedRegex(@"sataxis:dpapi:[A-Za-z0-9:+/=]+")]
    private static partial Regex Protected();
    [GeneratedRegex("(?i)(\"[^\"]*(?:password|passwd|pwd|secret|token|authorization|apikey|api_key|accesskey|access_key|privatekey|private_key|subscriptionkey|credential|connectionstring|connection_string|encryptedvalue|protectedvalue)[^\"]*\"\\s*:\\s*)\"(?:\\\\.|[^\"])*\"")]
    private static partial Regex JsonSecret();
    [GeneratedRegex(@"(?i)(\b(?:password|passwd|pwd|secret|token|authorization|apikey|api_key|accesskey|access_key|privatekey|private_key|subscriptionkey|bindpassword|smtppassword|clientsecret)\s*[=:]\s*)(?:""[^""]*""|'[^']*'|[^;\r\n,|&]+)")]
    private static partial Regex SecretAssignment();
}
