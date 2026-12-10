namespace SATAxis.Application.Common;

public static class PersonNameSearch
{
    public static bool ContainsEitherOrder(string? fullName, string search)
    {
        if (string.IsNullOrWhiteSpace(fullName) || string.IsNullOrWhiteSpace(search)) return false;

        var words = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (Contains(fullName, search)) return true;

        for (var split = 1; split < words.Length; split++)
        {
            var reversed = string.Join(' ', words.Skip(split)) + " " + string.Join(' ', words.Take(split));
            if (Contains(reversed, search)) return true;
        }
        return false;
    }

    public static bool Contains(string? value, string search) => AccentInsensitiveText.Contains(value, search);
}
