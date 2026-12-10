using System.Globalization;
using System.Text.RegularExpressions;

namespace SATAxis.Infrastructure.Services;

internal sealed record MatrixImportValidity(DateTimeOffset? ValidFrom, DateTimeOffset? ValidTo)
{
    internal static bool ValidateColumns(IReadOnlyCollection<string> columns, out string message)
    {
        var duplicated = columns.Where(x => x.Equals("ValidFrom", StringComparison.OrdinalIgnoreCase)
                || x.Equals("ValidTo", StringComparison.OrdinalIgnoreCase))
            .GroupBy(x => x, StringComparer.OrdinalIgnoreCase).FirstOrDefault(x => x.Count() > 1);
        message = duplicated is null ? string.Empty : $"La columna de vigencia {duplicated.Key} está repetida.";
        return duplicated is null;
    }

    internal static MatrixImportValidity Read(IReadOnlyDictionary<string, string> values)
    {
        var start = ReadInstant(values, "ValidFrom");
        var end = ReadInstant(values, "ValidTo");
        if (start.HasValue && end.HasValue && end <= start)
            throw new InvalidOperationException("ValidTo debe ser posterior a ValidFrom; el instante final queda excluido.");
        return new(start, end);
    }

    private static DateTimeOffset? ReadInstant(IReadOnlyDictionary<string, string> values, string field)
    {
        var columns = values.Where(x => x.Key.Equals(field, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (columns.Length > 1)
            throw new InvalidOperationException($"La columna {field} está repetida con distinta capitalización.");
        var value = columns.SingleOrDefault().Value?.Trim();
        if (string.IsNullOrEmpty(value)) return null;
        if (!Regex.IsMatch(value, @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(?::\d{2}(?:\.\d{1,7})?)?(?:Z|[+-]\d{2}:\d{2})$",
                RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1))
            || !DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var instant))
            throw new InvalidOperationException($"{field} debe indicar fecha, hora y zona explícitas en formato ISO 8601; por ejemplo, 2026-11-30T18:00:00-03:00.");
        return instant;
    }
}
