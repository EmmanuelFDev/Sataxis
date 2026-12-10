namespace SATAxis.Application.Configuration;

public static class SystemCronSchedule
{
    private static readonly IReadOnlyDictionary<string, int> WeekDays = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["SUN"] = 0, ["MON"] = 1, ["TUE"] = 2, ["WED"] = 3,
        ["THU"] = 4, ["FRI"] = 5, ["SAT"] = 6
    };

    public static bool Equivalent(string before, string after)
    {
        if (before == after) return true;
        var original = Fields(before);
        var proposed = Fields(after);
        return original.Length == 5 && proposed.Length == 5
            && original.Zip(proposed).All(pair => pair.First.Split(',').Order(StringComparer.Ordinal)
                .SequenceEqual(pair.Second.Split(',').Order(StringComparer.Ordinal)));
    }

    public static void Validate(string expression)
    {
        var fields = Fields(expression);
        if (fields.Length != 5) throw new InvalidOperationException("La expresión cron debe contener cinco campos.");
        var bounds = new (int Min, int Max)[] { (0, 59), (0, 23), (1, 31), (1, 12) };
        for (var index = 0; index < fields.Length; index++)
        {
            var tokens = fields[index].Split(',');
            if (tokens.Any(string.IsNullOrWhiteSpace))
                throw new InvalidOperationException("La expresión cron contiene alternativas vacías.");
            var keys = index == 4 ? tokens.Select(NormalizeWeekDayToken) : tokens;
            if (keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != tokens.Length)
                throw new InvalidOperationException("La expresión cron contiene alternativas repetidas en un campo.");
            foreach (var token in tokens)
            {
                if (index == 4) MatchesWeekDay(token, new DateTime(2000, 1, 1));
                else MatchesNumber(token, bounds[index].Min, bounds[index].Min, bounds[index].Max);
            }
        }
    }

    private static string[] Fields(string expression) =>
        expression.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static DateTimeOffset? GetNextOccurrence(
        string expression,
        DateTimeOffset afterUtc,
        TimeZoneInfo systemTimeZone
    )
    {
        var fields = Fields(expression);
        if (fields.Length != 5)
        {
            throw new InvalidOperationException("La expresión cron debe contener cinco campos.");
        }

        var localAfter = SystemTimeZoneConversion.ToSystemTime(afterUtc, systemTimeZone).DateTime;
        var candidate = new DateTime(localAfter.Year, localAfter.Month, localAfter.Day, localAfter.Hour, localAfter.Minute, 0).AddMinutes(1);
        var limit = candidate.AddYears(10);
        while (candidate < limit)
        {
            if (Matches(fields, candidate))
            {
                var occurrence = SystemTimeZoneConversion.ResolveLocal(candidate, systemTimeZone).OccursAtUtc;
                if (occurrence > afterUtc)
                {
                    return occurrence;
                }
            }
            candidate = candidate.AddMinutes(1);
        }
        return null;
    }

    private static bool Matches(
        IReadOnlyList<string> fields,
        DateTime value
    )
    {
        if (!MatchesNumber(fields[0], value.Minute, 0, 59))
        {
            return false;
        }
        if (!MatchesNumber(fields[1], value.Hour, 0, 23))
        {
            return false;
        }
        if (!MatchesNumber(fields[3], value.Month, 1, 12))
        {
            return false;
        }
        var dayOfMonth = MatchesNumber(fields[2], value.Day, 1, 31);
        var dayOfWeek = MatchesWeekDay(fields[4], value);
        var dayOfMonthRestricted = fields[2] != "*";
        var dayOfWeekRestricted = fields[4] != "*";
        return dayOfMonthRestricted && dayOfWeekRestricted
            ? dayOfMonth || dayOfWeek
            : dayOfMonth && dayOfWeek;
    }

    private static bool MatchesWeekDay(
        string field,
        DateTime value
    )
    {
        if (field == "*")
        {
            return true;
        }
        foreach (var token in field.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (token.EndsWith('L'))
            {
                var weekDay = ParseWeekDay(token[..^1]);
                if ((int)value.DayOfWeek == weekDay && value.AddDays(7).Month != value.Month)
                {
                    return true;
                }
                continue;
            }
            var ordinalSeparator = token.IndexOf('#');
            if (ordinalSeparator > 0)
            {
                var weekDay = ParseWeekDay(token[..ordinalSeparator]);
                if (!int.TryParse(token[(ordinalSeparator + 1)..], out var ordinal) || ordinal is < 1 or > 5)
                {
                    throw new InvalidOperationException($"El ordinal cron '{token}' no es válido.");
                }
                if ((int)value.DayOfWeek == weekDay && ((value.Day - 1) / 7) + 1 == ordinal)
                {
                    return true;
                }
                continue;
            }
            if (MatchesNumber(NormalizeWeekDayToken(token), (int)value.DayOfWeek, 0, 6))
            {
                return true;
            }
        }
        return false;
    }

    private static bool MatchesNumber(
        string field,
        int value,
        int minimum,
        int maximum
    )
    {
        if (field == "*")
        {
            return true;
        }
        foreach (var token in field.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var stepParts = token.Split('/', 2, StringSplitOptions.TrimEntries);
            var step = 1;
            if (stepParts.Length == 2 && (!int.TryParse(stepParts[1], out step) || step <= 0))
            {
                throw new InvalidOperationException($"El paso cron '{token}' no es válido.");
            }
            var range = stepParts[0];
            var start = minimum;
            var end = maximum;
            if (range != "*")
            {
                var rangeParts = range.Split('-', 2, StringSplitOptions.TrimEntries);
                if (!int.TryParse(rangeParts[0], out start))
                {
                    throw new InvalidOperationException($"El valor cron '{token}' no es válido.");
                }
                end = start;
                if (rangeParts.Length == 2 && !int.TryParse(rangeParts[1], out end))
                    throw new InvalidOperationException($"El rango cron '{token}' no es válido.");
            }
            if (start < minimum || end > maximum || start > end)
            {
                throw new InvalidOperationException($"El rango cron '{token}' está fuera de límites.");
            }
            if (value >= start && value <= end && (value - start) % step == 0)
            {
                return true;
            }
        }
        return false;
    }

    private static string NormalizeWeekDayToken(
        string token
    )
    {
        foreach (var pair in WeekDays)
        {
            token = token.Replace(pair.Key, pair.Value.ToString(), StringComparison.OrdinalIgnoreCase);
        }
        return token == "7" ? "0" : token;
    }

    private static int ParseWeekDay(
        string token
    )
    {
        var normalized = NormalizeWeekDayToken(token);
        if (!int.TryParse(normalized, out var value) || value is < 0 or > 6)
        {
            throw new InvalidOperationException($"El día de semana cron '{token}' no es válido.");
        }
        return value;
    }
}
