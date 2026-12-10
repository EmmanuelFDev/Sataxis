using System.Text.RegularExpressions;

namespace SATAxis.Infrastructure.Services;

internal static class SqlReadOnlyStatementValidator
{
    internal static string? ValidateExhaustiveInventory(string sql)
    {
        var scrubbed = ScrubLiteralsAndIdentifiers(sql);
        return Regex.IsMatch(scrubbed, "\\b(TOP|OFFSET|FETCH)\\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            ? "La consulta personalizada de accesos no puede limitar filas con TOP, OFFSET ni FETCH; debe devolver todos los accesos."
            : null;
    }

    internal static string? Validate(
        string sql
    )
    {
        var normalized = sql.Trim();
        if (normalized.Contains("--", StringComparison.Ordinal)
            || normalized.Contains("/*", StringComparison.Ordinal)
            || normalized.Contains("*/", StringComparison.Ordinal))
        {
            return "No se admiten comentarios SQL en consultas operativas.";
        }

        var scrubbed = ScrubLiteralsAndIdentifiers(normalized).Trim();

        while (scrubbed.EndsWith(';'))
        {
            scrubbed = scrubbed[..^1].TrimEnd();
        }

        if (scrubbed.Contains(';'))
        {
            return "No se admiten lotes ni varias sentencias SQL.";
        }

        if (!Regex.IsMatch(
            scrubbed,
            "^(SELECT|WITH)\\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
        ))
        {
            return "La consulta debe comenzar con SELECT o WITH.";
        }

        if (Regex.IsMatch(
            scrubbed,
            "\\b(INSERT|UPDATE|DELETE|MERGE|EXEC|EXECUTE|ALTER|CREATE|DROP|TRUNCATE|GRANT|REVOKE|DENY|DBCC|BACKUP|RESTORE|BULK|OPENROWSET|OPENQUERY|OPENDATASOURCE|INTO)\\b|\\bNEXT\\s+VALUE\\s+FOR\\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
        ))
        {
            return "La consulta contiene una operación que puede modificar estado o ejecutar código.";
        }

        return null;
    }

    private static string ScrubLiteralsAndIdentifiers(string sql) => Regex.Replace(
            sql,
            "N?'(?:''|[^'])*'|\"(?:\"\"|[^\"])*\"|\\[(?:\\]\\]|[^\\]])*\\]",
            string.Empty,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
        );
}
