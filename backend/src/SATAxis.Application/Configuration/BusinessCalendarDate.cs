namespace SATAxis.Application.Configuration;

/// <summary>
/// Convierte fechas civiles del negocio sin tratarlas como instantes UTC implícitos.
/// </summary>
public static class BusinessCalendarDate
{
    public static DateOnly FromInstant(
        DateTimeOffset instant,
        TimeZoneInfo timeZone) =>
        DateOnly.FromDateTime(SystemTimeZoneConversion.ToSystemTime(instant, timeZone).DateTime);

    public static DateTimeOffset StartUtc(
        DateOnly date,
        TimeZoneInfo timeZone) =>
        SystemTimeZoneConversion.ResolveLocal(date.ToDateTime(TimeOnly.MinValue), timeZone).OccursAtUtc;

    public static DateTimeOffset EndExclusiveUtc(
        DateOnly inclusiveEndDate,
        TimeZoneInfo timeZone) =>
        StartUtc(inclusiveEndDate.AddDays(1), timeZone);
}
