using System.Text.RegularExpressions;

namespace SATAxis.Infrastructure.Services;

internal static class SqlAccessScopeCommandValidator
{
    public static string? Validate(string? command, string parameter = "@ResourceExternalScope")
    {
        if (string.IsNullOrWhiteSpace(command)) return "La operación con ámbito requiere una consulta SQL.";
        // Un comentario, literal o identificador no constituye consumo del parámetro.
        var executable = Regex.Replace(command,
            "N?'(?:''|[^'])*'|\"(?:\"\"|[^\"])*\"|\\[(?:\\]\\]|[^\\]])*\\]|--[^\\r\\n]*|/\\*[\\s\\S]*?\\*/",
            string.Empty, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return Regex.IsMatch(executable, "(?<![@\\w])" + Regex.Escape(parameter) + "\\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            ? null : $"La consulta SQL del acceso con ámbito debe utilizar {parameter}.";
    }
}
