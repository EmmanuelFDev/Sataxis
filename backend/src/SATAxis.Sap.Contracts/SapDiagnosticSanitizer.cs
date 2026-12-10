using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace SATAxis.Sap.Contracts;

/// <summary>Depuración antes de cruzar el límite del proceso NCo, independiente de su versión.</summary>
public static class SapDiagnosticSanitizer
{
    public static string Clean(string? text, params string[] secrets)
    {
        var value = text ?? "";
        foreach (var secret in secrets.Where(s => !string.IsNullOrEmpty(s)).Distinct().OrderByDescending(s => s.Length))
        {
            value = value.Replace(secret, "[REDACTED]");
            // Algunos proveedores incluyen el valor escapado como JSON.
            var escaped = secret.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");
            if (escaped != secret) value = value.Replace(escaped, "[REDACTED]");
        }
        value = Regex.Replace(value, @"(?i)\bBearer\s+[^\s,;]+", "Bearer [REDACTED]");
        value = Regex.Replace(value, @"(?i)(\b(?:password|passwd|pwd|passwd64|secret|token|authorization|api_?key|user(?:name)?|mypasswd|ashost|mshost)\s*[=:]\s*)(?:""[^""]*""|'[^']*'|[^;\r\n,|&]+)", "$1[REDACTED]");
        value = Regex.Replace(value, "(?i)(\"(?:password|passwd|pwd|secret|token|authorization|username)\"\\s*:\\s*)\"(?:\\\\.|[^\"])*\"", "$1\"[REDACTED]\"");
        value = Regex.Replace(value, @"sataxis:dpapi:[A-Za-z0-9:+/=]+", "[REDACTED]");
        // El límite se aplica después de retirar secretos, para no publicar un secreto cortado.
        return value.Length <= 8192 ? value : value.Substring(0, 8192) + " [detalle truncado]";
    }
}
