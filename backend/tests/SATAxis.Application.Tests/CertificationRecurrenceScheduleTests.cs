using SATAxis.Application.Certification;

namespace SATAxis.Application.Tests;

public sealed class CertificationRecurrenceScheduleTests
{
    [Theory]
    [InlineData(CertificationRecurrenceFrequencies.Daily, null, null, null, null, 1, null, "30 8 * * *", "Todos los días a las 08:30")]
    [InlineData(CertificationRecurrenceFrequencies.Weekly, DayOfWeek.Monday, null, null, null, 1, null, "30 8 * * 1", "Todos los Lunes a las 08:30")]
    [InlineData(CertificationRecurrenceFrequencies.Monthly, null, CertificationRecurrenceDayModes.DayOfMonth, 15, null, 1, null, "30 8 15 * *", "Una vez al mes día 15 a las 08:30")]
    [InlineData(CertificationRecurrenceFrequencies.Monthly, DayOfWeek.Tuesday, CertificationRecurrenceDayModes.Relative, null, CertificationRecurrenceWeekOrdinals.Second, 3, 1, "30 8 * 1,4,7,10 2#2", "Una vez cada tres meses, Segundo Martes, desde Enero a las 08:30")]
    [InlineData(CertificationRecurrenceFrequencies.Annual, DayOfWeek.Saturday, CertificationRecurrenceDayModes.Relative, null, CertificationRecurrenceWeekOrdinals.Last, 1, 3, "30 8 * 3 6L", "Una vez al año, Último Sábado de Marzo a las 08:30")]
    public void GeneratesExtendedCronAndSpanishDescription(
        string frequency,
        DayOfWeek? weekDay,
        string? dayMode,
        int? dayOfMonth,
        string? ordinal,
        int monthInterval,
        int? month,
        string expectedCron,
        string expectedDescription
    )
    {
        var definition = Definition(frequency, new DateTime(2028, 1, 1, 8, 30, 0), weekDay, dayMode, dayOfMonth, ordinal, monthInterval, month);

        Assert.Null(CertificationRecurrenceSchedule.Validate(definition));
        Assert.Equal(expectedCron, CertificationRecurrenceSchedule.ToCronExpression(definition));
        Assert.Equal(expectedDescription, CertificationRecurrenceSchedule.Describe(definition));
    }

    [Fact]
    public void DailyAndWeeklyOccurrencesStartOnOrAfterTheInitialDate()
    {
        var daily = Definition(CertificationRecurrenceFrequencies.Daily, new DateTime(2028, 1, 3, 9, 0, 0));
        var weekly = Definition(CertificationRecurrenceFrequencies.Weekly, new DateTime(2028, 1, 4, 9, 0, 0), DayOfWeek.Monday);

        Assert.Equal(new DateTime(2028, 1, 5, 9, 0, 0), CertificationRecurrenceSchedule.GetOccurrence(daily, 3, TimeZoneInfo.Utc)!.LocalDateTime);
        Assert.Equal(new DateTime(2028, 1, 10, 9, 0, 0), CertificationRecurrenceSchedule.GetOccurrence(weekly, 1, TimeZoneInfo.Utc)!.LocalDateTime);
        Assert.Equal(new DateTime(2028, 1, 17, 9, 0, 0), CertificationRecurrenceSchedule.GetOccurrence(weekly, 2, TimeZoneInfo.Utc)!.LocalDateTime);
    }

    [Fact]
    public void ShortMonthsUseTheirLastDayAndLeapYearsRemainCalendarCorrect()
    {
        var definition = Definition(
            CertificationRecurrenceFrequencies.Monthly,
            new DateTime(2028, 1, 1, 10, 0, 0),
            dayMode: CertificationRecurrenceDayModes.DayOfMonth,
            dayOfMonth: 31);

        Assert.Equal(new DateTime(2028, 1, 31, 10, 0, 0), CertificationRecurrenceSchedule.GetOccurrence(definition, 1, TimeZoneInfo.Utc)!.LocalDateTime);
        Assert.Equal(new DateTime(2028, 2, 29, 10, 0, 0), CertificationRecurrenceSchedule.GetOccurrence(definition, 2, TimeZoneInfo.Utc)!.LocalDateTime);
        Assert.Equal(new DateTime(2028, 3, 31, 10, 0, 0), CertificationRecurrenceSchedule.GetOccurrence(definition, 3, TimeZoneInfo.Utc)!.LocalDateTime);
    }

    [Fact]
    public void RelativeAndQuarterlyOccurrencesRespectOrdinalAndStartMonth()
    {
        var definition = Definition(
            CertificationRecurrenceFrequencies.Monthly,
            new DateTime(2028, 2, 20, 10, 0, 0),
            DayOfWeek.Tuesday,
            CertificationRecurrenceDayModes.Relative,
            weekOrdinal: CertificationRecurrenceWeekOrdinals.Second,
            monthInterval: 3,
            month: 1);

        Assert.Equal(new DateTime(2028, 4, 11, 10, 0, 0), CertificationRecurrenceSchedule.GetOccurrence(definition, 1, TimeZoneInfo.Utc)!.LocalDateTime);
        Assert.Equal(new DateTime(2028, 7, 11, 10, 0, 0), CertificationRecurrenceSchedule.GetOccurrence(definition, 2, TimeZoneInfo.Utc)!.LocalDateTime);
    }

    [Fact]
    public void MonthlyCycleAndCronUseTheSameMonthPhase()
    {
        var definition = Definition(
            CertificationRecurrenceFrequencies.Monthly,
            new DateTime(2028, 2, 20, 10, 0, 0),
            dayMode: CertificationRecurrenceDayModes.DayOfMonth,
            dayOfMonth: 15,
            monthInterval: 3,
            month: 10);

        Assert.Equal("0 10 15 1,4,7,10 *", CertificationRecurrenceSchedule.ToCronExpression(definition));
        Assert.Equal(new DateTime(2028, 4, 15, 10, 0, 0), CertificationRecurrenceSchedule.GetOccurrence(definition, 1, TimeZoneInfo.Utc)!.LocalDateTime);
    }

    [Fact]
    public void EndDateAndOccurrenceLimitStopGeneration()
    {
        var definition = Definition(
            CertificationRecurrenceFrequencies.Monthly,
            new DateTime(2028, 1, 1, 8, 0, 0),
            dayMode: CertificationRecurrenceDayModes.DayOfMonth,
            dayOfMonth: 1,
            endLocalDate: new DateTime(2028, 3, 31),
            maxOccurrences: 2);

        Assert.NotNull(CertificationRecurrenceSchedule.GetOccurrence(definition, 2, TimeZoneInfo.Utc));
        Assert.Null(CertificationRecurrenceSchedule.GetOccurrence(definition, 3, TimeZoneInfo.Utc));
    }

    [Fact]
    public void DowntimeCoalescesPastOccurrencesIntoTheLatestDueOne()
    {
        var definition = Definition(
            CertificationRecurrenceFrequencies.Daily,
            new DateTime(2028, 3, 1, 8, 0, 0));

        var window = CertificationRecurrenceSchedule.GetDueWindow(
            definition,
            1,
            new DateTimeOffset(2028, 3, 3, 12, 0, 0, TimeSpan.Zero),
            TimeZoneInfo.Utc);

        Assert.Equal(3, window.LatestDue!.SequenceNumber);
        Assert.Equal(2, window.SkippedBeforeLatest);
        Assert.Equal(4, window.Next!.SequenceNumber);
    }

    [Fact]
    public void InvalidDstTimeMovesToTheFirstValidMinute()
    {
        var definition = Definition(
            CertificationRecurrenceFrequencies.Annual,
            new DateTime(2028, 1, 1, 2, 30, 0),
            dayMode: CertificationRecurrenceDayModes.DayOfMonth,
            dayOfMonth: 12,
            month: 3);

        var occurrence = CertificationRecurrenceSchedule.GetOccurrence(definition, 1, EasternTimeZone());

        Assert.Equal(new DateTime(2028, 3, 12, 3, 0, 0), occurrence!.LocalDateTime);
        Assert.Equal(new DateTimeOffset(2028, 3, 12, 7, 0, 0, TimeSpan.Zero), occurrence.OccursAtUtc);
    }

    [Fact]
    public void AmbiguousDstTimeUsesTheFirstOccurrence()
    {
        var definition = Definition(
            CertificationRecurrenceFrequencies.Annual,
            new DateTime(2028, 1, 1, 1, 30, 0),
            dayMode: CertificationRecurrenceDayModes.DayOfMonth,
            dayOfMonth: 5,
            month: 11);

        var occurrence = CertificationRecurrenceSchedule.GetOccurrence(definition, 1, EasternTimeZone());

        Assert.Equal(new DateTimeOffset(2028, 11, 5, 5, 30, 0, TimeSpan.Zero), occurrence!.OccursAtUtc);
    }

    private static CertificationRecurrenceDefinition Definition(
        string frequency,
        DateTime startLocal,
        DayOfWeek? weekDay = null,
        string? dayMode = null,
        int? dayOfMonth = null,
        string? weekOrdinal = null,
        int monthInterval = 1,
        int? month = null,
        DateTime? endLocalDate = null,
        int? maxOccurrences = null
    )
    {
        return new(frequency, startLocal, weekDay, dayMode, dayOfMonth, weekOrdinal, monthInterval, month, endLocalDate, maxOccurrences);
    }

    private static TimeZoneInfo EasternTimeZone()
    {
        foreach (var candidate in new[] { "America/New_York", "Eastern Standard Time" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(candidate);
            }
            catch (TimeZoneNotFoundException)
            {
            }
        }

        throw new InvalidOperationException("El entorno de pruebas no tiene una zona horaria del este de Estados Unidos.");
    }
}
