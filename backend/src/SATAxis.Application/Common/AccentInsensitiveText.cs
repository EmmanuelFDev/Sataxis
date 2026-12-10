using System.Globalization;

namespace SATAxis.Application.Common;

public static class AccentInsensitiveText
{
    private static readonly CompareInfo Spanish = CultureInfo.GetCultureInfo("es-AR").CompareInfo;
    private const CompareOptions SearchOptions = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    public static bool Contains(string? value, string? search) =>
        !string.IsNullOrWhiteSpace(value)
        && !string.IsNullOrWhiteSpace(search)
        && Spanish.IndexOf(value, search.Trim(), SearchOptions) >= 0;

    public static bool Equals(string? left, string? right) =>
        Spanish.Compare(left ?? string.Empty, right ?? string.Empty, SearchOptions) == 0;

    public static bool ContainsEveryTerm(string? value, string? search)
    {
        if (string.IsNullOrWhiteSpace(search)) return true;
        if (string.IsNullOrWhiteSpace(value)) return false;

        return search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .All(term => Spanish.IndexOf(value, term, SearchOptions) >= 0);
    }
}
