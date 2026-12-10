using SATAxis.Application.Configuration;

namespace SATAxis.Application.Certification;

public static class CertificationRecurrenceSchedule
{
    private static readonly IReadOnlySet<int> AllowedMonthIntervals = new HashSet<int> { 1, 2, 3, 4, 6 };
    private static readonly string[] WeekDayNames =
    [
        "Domingo", "Lunes", "Martes", "Miércoles", "Jueves", "Viernes", "Sábado"
    ];
    private static readonly string[] MonthNames =
    [
        "", "Enero", "Febrero", "Marzo", "Abril", "Mayo", "Junio",
        "Julio", "Agosto", "Septiembre", "Octubre", "Noviembre", "Diciembre"
    ];

    public const int MaximumOccurrences = 1200;

    public static string? Validate(
        CertificationRecurrenceDefinition definition
    )
    {
        if (!CertificationRecurrenceFrequencies.All.Contains(definition.Frequency, StringComparer.Ordinal))
        {
            return "La frecuencia debe ser diaria, semanal, mensual o anual.";
        }
        if (definition.Frequency == CertificationRecurrenceFrequencies.Weekly && definition.WeekDay is null)
        {
            return "Seleccioná el día de la semana de la recurrencia.";
        }
        if (definition.Frequency is CertificationRecurrenceFrequencies.Monthly or CertificationRecurrenceFrequencies.Annual)
        {
            if (!CertificationRecurrenceDayModes.All.Contains(definition.DayMode ?? string.Empty, StringComparer.Ordinal))
            {
                return "Seleccioná si la programación usa un día del mes o un día relativo.";
            }
            if (definition.DayMode == CertificationRecurrenceDayModes.DayOfMonth)
            {
                if (definition.DayOfMonth is < 1 or > 31)
                {
                    return "El día del mes debe estar entre 1 y 31.";
                }
                if (definition.WeekOrdinal is not null || definition.WeekDay is not null)
                {
                    return "La programación por día del mes no admite ordinal ni día de la semana.";
                }
            }
            if (definition.DayMode == CertificationRecurrenceDayModes.Relative)
            {
                if (!CertificationRecurrenceWeekOrdinals.All.Contains(definition.WeekOrdinal ?? string.Empty, StringComparer.Ordinal)
                    || definition.WeekDay is null)
                {
                    return "Seleccioná el ordinal y el día de la semana de la programación relativa.";
                }
                if (definition.DayOfMonth is not null)
                {
                    return "La programación relativa no admite un día numérico del mes.";
                }
            }
        }
        if (definition.Frequency == CertificationRecurrenceFrequencies.Monthly)
        {
            if (!AllowedMonthIntervals.Contains(definition.MonthInterval))
            {
                return "El intervalo mensual debe ser mensual, bimestral, trimestral, cuatrimestral o semestral.";
            }
            if (definition.MonthInterval > 1 && definition.Month is < 1 or > 12)
            {
                return "Seleccioná el mes de inicio del intervalo mensual.";
            }
            if (definition.MonthInterval == 1 && definition.Month is not null)
            {
                return "El mes de inicio sólo corresponde a intervalos mayores a un mes.";
            }
        }
        else if (definition.MonthInterval != 1)
        {
            return "El intervalo de meses sólo corresponde a la frecuencia mensual.";
        }
        if (definition.Frequency == CertificationRecurrenceFrequencies.Annual && definition.Month is < 1 or > 12)
        {
            return "Seleccioná el mes de la recurrencia anual.";
        }
        if (definition.Frequency == CertificationRecurrenceFrequencies.Daily
            && (definition.WeekDay is not null || definition.DayMode is not null || definition.DayOfMonth is not null
                || definition.WeekOrdinal is not null || definition.Month is not null))
        {
            return "La programación diaria contiene campos que no corresponden a esa frecuencia.";
        }
        if (definition.Frequency == CertificationRecurrenceFrequencies.Weekly
            && (definition.DayMode is not null || definition.DayOfMonth is not null
                || definition.WeekOrdinal is not null || definition.Month is not null))
        {
            return "La programación semanal contiene campos que no corresponden a esa frecuencia.";
        }
        if (definition.EndLocalDate.HasValue && definition.EndLocalDate.Value.Date < definition.StartLocal.Date)
        {
            return "La fecha final de la recurrencia no puede ser anterior a la fecha inicial.";
        }
        if (definition.MaxOccurrences is <= 0 or > MaximumOccurrences)
        {
            return $"La cantidad de ocurrencias debe estar entre 1 y {MaximumOccurrences}.";
        }
        return null;
    }

    public static CertificationRecurrenceOccurrence? GetOccurrence(
        CertificationRecurrenceDefinition definition,
        int sequenceNumber,
        TimeZoneInfo systemTimeZone
    )
    {
        if (sequenceNumber <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sequenceNumber));
        }
        if (definition.MaxOccurrences.HasValue && sequenceNumber > definition.MaxOccurrences.Value)
        {
            return null;
        }

        var anchor = DateTime.SpecifyKind(definition.StartLocal, DateTimeKind.Unspecified);
        var first = FirstLocalOccurrence(definition, anchor);
        var local = definition.Frequency switch
        {
            CertificationRecurrenceFrequencies.Daily => first.AddDays(sequenceNumber - 1),
            CertificationRecurrenceFrequencies.Weekly => first.AddDays(checked((sequenceNumber - 1) * 7)),
            CertificationRecurrenceFrequencies.Monthly => OccurrenceInMonth(
                first.AddMonths(checked((sequenceNumber - 1) * definition.MonthInterval)), definition),
            CertificationRecurrenceFrequencies.Annual => OccurrenceInMonth(first.AddYears(sequenceNumber - 1), definition),
            _ => throw new ArgumentOutOfRangeException(nameof(definition), "La frecuencia de recurrencia no es válida.")
        };
        if (definition.EndLocalDate.HasValue && local.Date > definition.EndLocalDate.Value.Date)
        {
            return null;
        }

        var resolved = SystemTimeZoneConversion.ResolveLocal(local, systemTimeZone);
        return new CertificationRecurrenceOccurrence(sequenceNumber, resolved.LocalDateTime, resolved.OccursAtUtc);
    }

    public static CertificationRecurrenceDueWindow GetDueWindow(
        CertificationRecurrenceDefinition definition,
        int firstSequenceNumber,
        DateTimeOffset now,
        TimeZoneInfo systemTimeZone
    )
    {
        CertificationRecurrenceOccurrence? latestDue = null;
        var candidate = GetOccurrence(definition, firstSequenceNumber, systemTimeZone);
        while (candidate is not null && candidate.OccursAtUtc <= now)
        {
            latestDue = candidate;
            candidate = GetOccurrence(definition, candidate.SequenceNumber + 1, systemTimeZone);
        }

        return new CertificationRecurrenceDueWindow(
            latestDue,
            candidate,
            latestDue is null ? 0 : latestDue.SequenceNumber - firstSequenceNumber);
    }

    public static string ToCronExpression(
        CertificationRecurrenceDefinition definition
    )
    {
        var prefix = $"{definition.StartLocal.Minute} {definition.StartLocal.Hour}";
        return definition.Frequency switch
        {
            CertificationRecurrenceFrequencies.Daily => $"{prefix} * * *",
            CertificationRecurrenceFrequencies.Weekly => $"{prefix} * * {CronWeekDay(definition.WeekDay!.Value)}",
            CertificationRecurrenceFrequencies.Monthly => definition.DayMode == CertificationRecurrenceDayModes.Relative
                ? $"{prefix} * {CronMonths(definition)} {CronRelativeWeekDay(definition)}"
                : $"{prefix} {definition.DayOfMonth} {CronMonths(definition)} *",
            CertificationRecurrenceFrequencies.Annual => definition.DayMode == CertificationRecurrenceDayModes.Relative
                ? $"{prefix} * {definition.Month} {CronRelativeWeekDay(definition)}"
                : $"{prefix} {definition.DayOfMonth} {definition.Month} *",
            _ => throw new ArgumentOutOfRangeException(nameof(definition), "La frecuencia de recurrencia no es válida.")
        };
    }

    public static string Describe(
        CertificationRecurrenceDefinition definition
    )
    {
        var time = definition.StartLocal.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        return definition.Frequency switch
        {
            CertificationRecurrenceFrequencies.Daily => $"Todos los días a las {time}",
            CertificationRecurrenceFrequencies.Weekly => $"Todos los {WeekDayName(definition.WeekDay!.Value)} a las {time}",
            CertificationRecurrenceFrequencies.Monthly => DescribeMonthly(definition, time),
            CertificationRecurrenceFrequencies.Annual => $"Una vez al año, {DescribeDay(definition)} de {MonthName(definition.Month!.Value)} a las {time}",
            _ => throw new ArgumentOutOfRangeException(nameof(definition), "La frecuencia de recurrencia no es válida.")
        };
    }

    private static DateTime FirstLocalOccurrence(
        CertificationRecurrenceDefinition definition,
        DateTime anchor
    )
    {
        if (definition.Frequency == CertificationRecurrenceFrequencies.Daily)
        {
            return anchor;
        }
        if (definition.Frequency == CertificationRecurrenceFrequencies.Weekly)
        {
            var days = ((int)definition.WeekDay!.Value - (int)anchor.DayOfWeek + 7) % 7;
            return anchor.Date.AddDays(days).Add(anchor.TimeOfDay);
        }

        var monthAnchor = definition.Frequency == CertificationRecurrenceFrequencies.Annual
            ? new DateTime(anchor.Year, definition.Month!.Value, 1, anchor.Hour, anchor.Minute, anchor.Second, DateTimeKind.Unspecified)
            : definition.MonthInterval == 1
                ? new DateTime(anchor.Year, anchor.Month, 1, anchor.Hour, anchor.Minute, anchor.Second, DateTimeKind.Unspecified)
                : FirstCycleMonthOnOrAfter(anchor, definition.Month!.Value, definition.MonthInterval);
        var candidate = OccurrenceInMonth(monthAnchor, definition);
        var step = definition.Frequency == CertificationRecurrenceFrequencies.Annual ? 12 : definition.MonthInterval;
        return candidate < anchor ? OccurrenceInMonth(monthAnchor.AddMonths(step), definition) : candidate;
    }

    private static DateTime FirstCycleMonthOnOrAfter(
        DateTime anchor,
        int startMonth,
        int interval
    )
    {
        for (var month = anchor.Month; month <= 12; month++)
        {
            if (PositiveModulo(month - startMonth, interval) == 0)
            {
                return new DateTime(anchor.Year, month, 1, anchor.Hour, anchor.Minute, anchor.Second, DateTimeKind.Unspecified);
            }
        }
        for (var month = 1; month < anchor.Month; month++)
        {
            if (PositiveModulo(month - startMonth, interval) == 0)
            {
                return new DateTime(anchor.Year + 1, month, 1, anchor.Hour, anchor.Minute, anchor.Second, DateTimeKind.Unspecified);
            }
        }
        throw new InvalidOperationException("No se pudo resolver el primer mes del ciclo recurrente.");
    }

    private static DateTime OccurrenceInMonth(
        DateTime monthAnchor,
        CertificationRecurrenceDefinition definition
    )
    {
        var day = definition.DayMode == CertificationRecurrenceDayModes.Relative
            ? RelativeDay(monthAnchor.Year, monthAnchor.Month, definition.WeekOrdinal!, definition.WeekDay!.Value)
            : Math.Min(definition.DayOfMonth!.Value, DateTime.DaysInMonth(monthAnchor.Year, monthAnchor.Month));
        return new DateTime(monthAnchor.Year, monthAnchor.Month, day, monthAnchor.Hour, monthAnchor.Minute, monthAnchor.Second, DateTimeKind.Unspecified);
    }

    private static int RelativeDay(
        int year,
        int month,
        string ordinal,
        DayOfWeek weekDay
    )
    {
        if (ordinal == CertificationRecurrenceWeekOrdinals.Last)
        {
            var last = new DateTime(year, month, DateTime.DaysInMonth(year, month));
            return last.Day - ((int)last.DayOfWeek - (int)weekDay + 7) % 7;
        }
        var occurrence = ordinal switch
        {
            CertificationRecurrenceWeekOrdinals.First => 1,
            CertificationRecurrenceWeekOrdinals.Second => 2,
            CertificationRecurrenceWeekOrdinals.Third => 3,
            CertificationRecurrenceWeekOrdinals.Fourth => 4,
            _ => throw new ArgumentOutOfRangeException(nameof(ordinal), "El ordinal mensual no es válido.")
        };
        var first = new DateTime(year, month, 1);
        return 1 + ((int)weekDay - (int)first.DayOfWeek + 7) % 7 + (occurrence - 1) * 7;
    }

    private static string CronMonths(
        CertificationRecurrenceDefinition definition
    )
    {
        if (definition.MonthInterval == 1)
        {
            return "*";
        }
        var values = new List<int>();
        for (var month = definition.Month!.Value; month <= 12; month += definition.MonthInterval)
        {
            values.Add(month);
        }
        for (var month = definition.Month.Value - definition.MonthInterval; month > 0; month -= definition.MonthInterval)
        {
            values.Add(month);
        }
        values.Sort();
        return string.Join(',', values);
    }

    private static string CronRelativeWeekDay(
        CertificationRecurrenceDefinition definition
    )
    {
        var day = CronWeekDay(definition.WeekDay!.Value);
        return definition.WeekOrdinal == CertificationRecurrenceWeekOrdinals.Last
            ? $"{day}L"
            : $"{day}#{OrdinalNumber(definition.WeekOrdinal!)}";
    }

    private static string DescribeMonthly(
        CertificationRecurrenceDefinition definition,
        string time
    )
    {
        var cadence = definition.MonthInterval switch
        {
            1 => "Una vez al mes",
            2 => "Una vez cada dos meses",
            3 => "Una vez cada tres meses",
            4 => "Una vez cada cuatro meses",
            6 => "Una vez cada seis meses",
            _ => throw new ArgumentOutOfRangeException(nameof(definition), "El intervalo mensual no es válido.")
        };
        var separator = definition.DayMode == CertificationRecurrenceDayModes.Relative ? ", " : " ";
        var startMonth = definition.MonthInterval > 1 ? $", desde {MonthName(definition.Month!.Value)}" : string.Empty;
        return $"{cadence}{separator}{DescribeDay(definition)}{startMonth} a las {time}";
    }

    private static string DescribeDay(
        CertificationRecurrenceDefinition definition
    )
    {
        return definition.DayMode == CertificationRecurrenceDayModes.Relative ? $"{OrdinalName(definition.WeekOrdinal!)} {WeekDayName(definition.WeekDay!.Value)}" : $"día {definition.DayOfMonth}";
    }

    private static int CronWeekDay(
        DayOfWeek value
    )
    {
        return (int)value;
    }
    private static int PositiveModulo(
        int value,
        int divisor
    )
    {
        return (value % divisor + divisor) % divisor;
    }
    private static int OrdinalNumber(
        string value
    )
    {
        return value switch
        {
            CertificationRecurrenceWeekOrdinals.First => 1,
            CertificationRecurrenceWeekOrdinals.Second => 2,
            CertificationRecurrenceWeekOrdinals.Third => 3,
            CertificationRecurrenceWeekOrdinals.Fourth => 4,
            _ => throw new ArgumentOutOfRangeException(nameof(value), "El ordinal mensual no es válido.")};
    }
    private static string WeekDayName(
        DayOfWeek value
    )
    {
        return WeekDayNames[(int)value];
    }
    private static string MonthName(
        int value
    )
    {
        return MonthNames[value];
    }
    private static string OrdinalName(
        string value
    )
    {
        return value switch
        {
            CertificationRecurrenceWeekOrdinals.First => "Primer",
            CertificationRecurrenceWeekOrdinals.Second => "Segundo",
            CertificationRecurrenceWeekOrdinals.Third => "Tercer",
            CertificationRecurrenceWeekOrdinals.Fourth => "Cuarto",
            CertificationRecurrenceWeekOrdinals.Last => "Último",
            _ => throw new ArgumentOutOfRangeException(nameof(value), "El ordinal mensual no es válido.")};
    }

}
